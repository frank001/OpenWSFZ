using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.Daemon.PskReporter;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// #225 (FR-150): the decoder now publishes DXpedition (type 0.1) and ARRL RTTY Roundup (type 3) texts. They are display only. Every parser that splits decode text
/// must neither throw nor mistake either form for a message to MyCall, with MyCall absent and present. (The one consumer that reads a <c>Reply</c> datagram's text,
/// <c>ExternalReportingService.TryExtractCallsign</c>, is covered in <c>ExternalReportingServiceTests</c>; the decode panel's responder highlight in
/// <c>web/js/decodeRowClasses.test.js</c>.) Synthetic Q-prefix calls only (NFR-021).
/// </summary>
public sealed class ContestFormConsumerTests
{
    private const string MyCall = "Q1OFZ";

    /// <summary>Both forms, in every call position, with MyCall absent and present (as the first call, the second, and as the hashed field's content).</summary>
    public static TheoryData<string> Rows => new()
    {
        "Q1ABC RR73; Q2XYZ <...> -12",
        "Q1ABC RR73; Q2XYZ <Q3FOX> +04",
        $"{MyCall} RR73; Q2XYZ <...> -12",
        $"Q1ABC RR73; {MyCall} <...> -12",
        $"Q1ABC RR73; Q2XYZ <{MyCall}> -12",
        "TU; Q1ABC Q2XYZ R 579 0123",
        "TU; Q1ABC Q2XYZ 579 0123",
        "Q1ABC Q2XYZ R 579 0123",
        "Q1ABC Q2XYZ 579 0123",
        $"TU; {MyCall} Q2XYZ R 579 0123",
        $"TU; Q1ABC {MyCall} 579 0123",
        $"{MyCall} Q2XYZ 579 0123",
        "TU; <...> Q2XYZ R 579 0123",
        // #343: a state/province in place of the serial, MyCall absent and present
        "Q1ABC Q2XYZ 579 CA",
        "TU; Q1ABC Q2XYZ R 579 NWT",
        $"{MyCall} Q2XYZ 579 MA",
        $"{MyCall} Q2XYZ R 599 PEI",
        $"TU; Q1ABC {MyCall} 599 DC",
    };

    [Theory(DisplayName = "FR-150: T5 QsoAnswererService.TryParseCq and TryParseMessage (the 3 / 2-token form) take neither form, without throwing")]
    [MemberData(nameof(Rows))]
    public void Answerer_Parsers_TakeNeither(string row)
    {
        QsoAnswererService.TryParseCq(row, out string cqCall, out string? cqGrid).Should().BeFalse();
        cqCall.Should().BeEmpty();
        cqGrid.Should().BeNull();

        QsoAnswererService.TryParseMessage(row, out string dest, out string src, out string payload).Should().BeFalse();
        (dest + src + payload).Should().BeEmpty();
    }

    [Theory(DisplayName = "FR-150: T5 QsoCallerService.TryParseMessage and TryParseResponder take neither form, without throwing (MyCall as the first token included)")]
    [MemberData(nameof(Rows))]
    public void Caller_Parsers_TakeNeither(string row)
    {
        QsoCallerService.TryParseMessage(row, out string dest, out string src, out string payload).Should().BeFalse();
        (dest + src + payload).Should().BeEmpty();

        QsoCallerService.TryParseResponder(row, MyCall, out string partner, out double freq, out string? grid, NullLogger.Instance).Should().BeFalse();
        partner.Should().BeEmpty();
        freq.Should().Be(0.0);
        grid.Should().BeNull();
    }

    [Theory(DisplayName = "FR-150: T5 PskSenderExtractor rejects both forms (a ';' or a hash field: nothing is reported)")]
    [MemberData(nameof(Rows))]
    public void PskSenderExtractor_RejectsBoth(string row)
    {
        PskSenderExtractor.TryExtract(row, MyCall, out PskSender? sender, out _).Should().BeFalse();
        sender.Should().BeNull();
    }
}
