using FluentAssertions;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// CQ-AP: the managed wiring of <c>decoder.cqApEnabled</c> (D2 flag). REMOVE-CLASSIC: the tests of the classic decoder's CQ-AP wiring (the flag reaching
/// <c>DecodeAll</c>, the tag carried from the native result, the per-cycle <c>cq-ap:</c> line, the plausibility filter and de-duplication of CQ-AP decodes) are
/// deleted with that decoder; the lean engine's CQ-AP (the flag in the lean request, the tier tag, the counts in the <c>lean:</c> line) is covered by the
/// <c>LeanEngine*</c> tests. Q-prefix calls only (NFR-021).
/// </summary>
public sealed class CqApDecoderWiringTests
{
    [Fact(DisplayName = "FR-103: CQ-AP D2: the decoder's flag starts false, and the config default is false (an absent key reads false)")]
    public void Flag_DefaultsToFalse()
    {
        var decoder = new Ft8Decoder(new FakeClock(new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc)));
        decoder.CqApEnabled.Should().BeFalse();
        new DecoderConfig().CqApEnabled.Should().BeFalse();
    }
}
