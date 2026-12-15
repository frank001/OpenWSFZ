using FluentAssertions;
using OpenWSFZ.Daemon;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>NOISE-HUM (FR-187; spec section 7 item 3): the alert rule on constructed hum series. Pure; no clock, no delay.</summary>
[Trait("Category", "Unit")]
public sealed class NoiseHumAlertTests
{
    private const double Base = 5.0;
    private const double Dial = 7.074;

    /// <summary>A fresh alert that has seen the 120 baseline cycles and the first 3 of the last 4 at the base level: one more cycle arms it.</summary>
    private static NoiseHumAlert Armed(out List<bool> states)
    {
        var alert = new NoiseHumAlert();
        states = [];
        for (int i = 0; i < NoiseHumAlert.ArmCycles - 1; i++)
            states.Add(alert.Add(Base, tx: false, Dial).Alert);
        return alert;
    }

    [Fact(DisplayName = "FR-187: the constants are the spec's 10.0 dB, 4 cycles, 120 cycles, 124 to arm")]
    public void Constants_AreTheSpecs()
    {
        NoiseHumAlert.AlertRiseDb.Should().Be(10.0);
        NoiseHumAlert.AlertCycles.Should().Be(4);
        NoiseHumAlert.BaselineCycles.Should().Be(120);
        NoiseHumAlert.ArmCycles.Should().Be(124);
    }

    [Fact(DisplayName = "FR-187: a flat series never raises the alert, and the baseline appears at the 124th cycle")]
    public void Flat_NeverOn()
    {
        var alert = Armed(out var states);
        var (on, baseline) = alert.Add(Base, false, Dial);
        for (int i = 0; i < 50; i++) states.Add(alert.Add(Base, false, Dial).Alert);

        on.Should().BeFalse();
        baseline.Should().Be(Base);
        states.Should().AllSatisfy(s => s.Should().BeFalse());
    }

    [Fact(DisplayName = "FR-187: a rise of exactly +10.0 dB held 4 cycles is on at the 4th, not the 3rd")]
    public void Step10_OnAtFourth()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);

        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeFalse("1st");
        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeFalse("2nd");
        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeFalse("3rd");
        var (on, baseline) = alert.Add(Base + 10.0, false, Dial);
        on.Should().BeTrue("4th");
        baseline.Should().Be(Base, "the median of the 120 before the last 4");
        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeTrue("it stays on while the rise holds");
    }

    [Fact(DisplayName = "FR-187: a rise of +9.9 dB never raises the alert")]
    public void Step99_NeverOn()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);

        for (int i = 0; i < 40; i++)
            alert.Add(Base + 9.9, false, Dial).Alert.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-187: a step held 3 cycles and then gone never raises the alert")]
    public void Step_HeldThree_NeverOn()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);

        for (int i = 0; i < 3; i++) alert.Add(Base + 20.0, false, Dial).Alert.Should().BeFalse();
        for (int i = 0; i < 10; i++) alert.Add(Base, false, Dial).Alert.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-187: the alert clears by itself once one of the last 4 cycles fails the test")]
    public void Alert_ClearsByItself()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);
        for (int i = 0; i < 4; i++) alert.Add(Base + 15.0, false, Dial);

        alert.Add(Base, false, Dial).Alert.Should().BeFalse("the newest cycle is back at the baseline");
    }

    [Fact(DisplayName = "FR-187: TX cycles inside the step are skipped: they do not count and leave the alert as it was")]
    public void TxCycles_AreSkipped()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);

        alert.Add(Base + 10.0, false, Dial);
        alert.Add(Base + 10.0, false, Dial);
        alert.Add(Base - 50.0, tx: true, Dial).Alert.Should().BeFalse("a TX cycle never counts toward the four, whatever its hum");
        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeFalse("only 3 non-TX cycles of the step so far");
        alert.Add(Base - 50.0, tx: true, Dial).Alert.Should().BeFalse();
        alert.Add(Base + 10.0, false, Dial).Alert.Should().BeTrue("the 4th non-TX cycle of the step");
        alert.Add(Base - 50.0, tx: true, Dial).Alert.Should().BeTrue("a TX cycle leaves the state as it was");
    }

    [Fact(DisplayName = "FR-187: TX cycles are not in the baseline")]
    public void TxCycles_NotInBaseline()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < 100; i++) alert.Add(Base, false, Dial);
        for (int i = 0; i < 60; i++) alert.Add(Base + 40.0, tx: true, Dial);   // our own signal: would drag a median up if it counted
        for (int i = 0; i < NoiseHumAlert.ArmCycles - 100; i++) alert.Add(Base, false, Dial);

        alert.Add(Base, false, Dial).Baseline.Should().Be(Base);
    }

    [Fact(DisplayName = "FR-187: fewer than 124 non-TX cycles never raise the alert, and there is no baseline yet")]
    public void FewerThan124_NeverOn()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < 119; i++) alert.Add(Base, false, Dial);
        for (int i = 0; i < 4; i++)
        {
            var (on, baseline) = alert.Add(Base + 30.0, false, Dial);
            on.Should().BeFalse();
            baseline.Should().BeNull();
        }
    }

    [Fact(DisplayName = "FR-187: the 124th cycle arms it: a step that fills the last four of 124 raises the alert")]
    public void Exactly124_Arms()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);
        for (int i = 0; i < 3; i++) alert.Add(Base + 12.0, false, Dial);

        alert.Add(Base + 12.0, false, Dial).Alert.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-187: a dial change resets the series, the baseline and the alert")]
    public void DialChange_Resets()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) alert.Add(Base, false, Dial);
        for (int i = 0; i < 4; i++) alert.Add(Base + 15.0, false, Dial);

        var (on, baseline) = alert.Add(Base + 15.0, false, 14.074);

        on.Should().BeFalse();
        baseline.Should().BeNull();
        // And it takes 124 cycles on the new band before it can speak again.
        for (int i = 0; i < NoiseHumAlert.BaselineCycles - 1; i++) alert.Add(Base, false, 14.074);
        for (int i = 0; i < 4; i++) alert.Add(Base + 15.0, false, 14.074);
        alert.Add(Base + 15.0, false, 14.074).Alert.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-187: a TX cycle on the other band also counts as the dial change")]
    public void DialChange_OnATxRow_Resets()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < NoiseHumAlert.ArmCycles; i++) alert.Add(Base, false, Dial);

        var (_, baseline) = alert.Add(Base, tx: true, 14.074);

        baseline.Should().BeNull("the series of the old band is gone");
    }

    [Fact(DisplayName = "FR-187: the baseline is the median, the mean of the two middle values for an even count")]
    public void Baseline_IsTheMedian()
    {
        var alert = new NoiseHumAlert();
        for (int i = 0; i < 60; i++) alert.Add(2.0, false, Dial);
        for (int i = 0; i < 60; i++) alert.Add(8.0, false, Dial);
        for (int i = 0; i < 3; i++) alert.Add(Base, false, Dial);

        alert.Add(Base, false, Dial).Baseline.Should().Be(5.0);
    }
}
