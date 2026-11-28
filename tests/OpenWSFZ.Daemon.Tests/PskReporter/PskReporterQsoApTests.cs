using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.PskReporter;
using Xunit;
using static OpenWSFZ.Daemon.Tests.PskReporter.PskTestSupport;

namespace OpenWSFZ.Daemon.Tests.PskReporter;

/// <summary>
/// QSO-AP (FR-103 / FR-108): a decode the QSO a-priori attempt made (<see cref="ApKind.Qso"/>) IS uploaded to PSK Reporter, like any decode, and is NOT counted under the <c>ap=</c> exclusion,
/// which stays <see cref="ApKind.Cq"/> only (Product Owner, 2026-11-28: a QSO-AP decode can only name the partner, who is on air). A <see cref="ApKind.Cq"/> decode in the same batch is still excluded.
/// Q-prefix calls only (NFR-021).
/// </summary>
public sealed class PskReporterQsoApTests
{
    private const double Dial20m = 14.074;
    private const uint Session = 0xA1B2C3D4;

    private static DecodeResult Tagged(string message, ApKind kind) => Decode(message) with { ApKind = kind };

    [Fact(DisplayName = "QSO-AP: an ApKind.Qso decode is uploaded and not counted under ap=; an ApKind.Cq decode in the same batch is still excluded and counted")]
    public void QsoDecode_IsUploaded_AndNotCountedUnderAp_WhileCqIsStillExcluded()
    {
        var log = new CapturingLogger<PskReporterEngine>();
        var engine = new PskReporterEngine(() => Identity(), log, Session);
        engine.Activate(T0, TimeSpan.Zero);

        engine.Ingest(Batch(T0, Dial20m,
            Tagged("Q1ABC Q2XYZ JO22", ApKind.Qso),     // a reply to MyCall from the partner: the sender is Q2XYZ
            Tagged("CQ Q3GHI JO22", ApKind.Cq),
            Tagged("CQ Q4JKL JO22", ApKind.None)), T0);

        var datagram = engine.Prepare(T0);
        datagram.Should().NotBeNull();
        engine.Complete(datagram!, sent: true, T0);
        var spots = ParseSpots(datagram!.Bytes).Select(s => s.Call).ToList();
        spots.Should().Contain("Q2XYZ", "a QSO-AP decode is uploaded like any decode");
        spots.Should().Contain("Q4JKL");
        spots.Should().NotContain("Q3GHI", "the CQ-AP exclusion is unchanged");

        var window = engine.GetStatus().Window;
        window.Seen.Should().Be(3);
        window.Ap.Should().Be(1, "only the Cq decode is counted under ap=");
        window.Reported.Should().Be(2);
    }
}
