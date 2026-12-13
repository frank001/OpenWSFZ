using FluentAssertions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Rig;
using OpenWSFZ.Rig.Internal;
using Xunit;

namespace OpenWSFZ.Rig.Tests;

/// <summary>
/// The <see cref="IRigControl"/> half of <see cref="RigctldConnection"/> (issue #252, FR-113):
/// whole-token capability parsing, invariant-culture number parsing and the exact commands sent.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigctldRigControlTests
{
    private static (RigctldConnection Sut, ITcpConnection Tcp) Make(params string[] lines)
    {
        var tcp = Substitute.For<ITcpConnection>();
        tcp.ReceiveLineAsync(Arg.Any<CancellationToken>())
           .Returns(lines[0], lines.Skip(1).ToArray());
        return (new RigctldConnection("127.0.0.1", 4532, tcp), tcp);
    }

    [Fact(DisplayName = "FR-113: the power capability is the whole token RFPOWER(, never the prefix RF")]
    public void ParseCapabilities_RfGainOnly_NoPower()
    {
        var caps = RigctldConnection.ParseCapabilities(new[]
        {
            "Get level: PREAMP(0..0/0) RF(0.000000..1.000000/0.003922) SQL(0..0/0)",
            "Set level: RF(0.000000..1.000000/0.003922)",
            "Mode list: AM CW USB",
        });

        caps.PowerReadable.Should().BeFalse();
        caps.PowerSettable.Should().BeFalse();
        caps.Modes.Should().Equal("AM", "CW", "USB");
    }

    [Fact(DisplayName = "FR-113: RFPOWER( gives readable, settable, its range and the watts conversion flag; nested Mode list lines are ignored")]
    public void ParseCapabilities_WithPower_RangeAndModes()
    {
        var caps = RigctldConnection.ParseCapabilities(new[]
        {
            "Get level: RF(0.000000..1.000000/0.003922) RFPOWER(0.050000..1.000000/0.003922)",
            "Set level: RFPOWER(0.050000..0.900000/0.003922)",
            "Mode list: AM CW PKTUSB",
            "\t\tMode list: AM",
            "Can get power2mW:\tY",
        });

        caps.PowerReadable.Should().BeTrue();
        caps.PowerSettable.Should().BeTrue();
        caps.PowerMin.Should().Be(0.05);
        caps.PowerMax.Should().Be(0.9);
        caps.WattsConversion.Should().BeTrue();
        caps.Modes.Should().Equal("AM", "CW", "PKTUSB");
    }

    [Theory(DisplayName = "FR-113: an integer text such as 0 is a valid power fraction, parsed with the invariant culture")]
    [InlineData("0", 0.0)]
    [InlineData("0.5", 0.5)]
    [InlineData("1", 1.0)]
    public async Task GetRfPowerFraction_ParsesInvariant(string line, double expected)
    {
        var (sut, tcp) = Make(line);

        (await sut.GetRfPowerFractionAsync()).Should().Be(expected);
        await tcp.Received(1).SendAsync(@"\get_level RFPOWER" + "\n", Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-113: RPRT on a level read is an InvalidOperationException (a null field upstream, not a link failure)")]
    public async Task GetRfPowerFraction_Rprt_Throws()
    {
        var (sut, _) = Make("RPRT -11");

        var act = () => sut.GetRfPowerFractionAsync();

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*RPRT -11*");
    }

    [Fact(DisplayName = "FR-113: watts conversion sends power2mW with the frequency in Hz and the mode, and returns watts")]
    public async Task FractionToWatts_SendsCommandAndConverts()
    {
        var (sut, tcp) = Make("50000");

        var watts = await sut.FractionToWattsAsync(0.5, 14.074, "PKTUSB");

        watts.Should().Be(50.0);
        await tcp.Received(1).SendAsync(@"\power2mW 0.5 14074000 PKTUSB" + "\n", Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-113: get_mode returns the token and consumes the passband line")]
    public async Task GetMode_ConsumesPassband()
    {
        var (sut, tcp) = Make("PKTUSB", "15000");

        (await sut.GetModeAsync()).Should().Be("PKTUSB");
        await tcp.Received(2).ReceiveLineAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-113: set_mode sends the token with passband 0 and checks the acknowledgement")]
    public async Task SetMode_SendsPassbandZero()
    {
        var (sut, tcp) = Make("RPRT 0");

        await sut.SetModeAsync("USB");

        await tcp.Received(1).SendAsync(@"\set_mode USB 0" + "\n", Arg.Any<CancellationToken>());
    }

    [Theory(DisplayName = "FR-113: a mode token that is not letters and digits is never sent (no command injection)")]
    [InlineData("USB 0\n\\set_ptt 1")]
    [InlineData("")]
    [InlineData("A B")]
    public async Task SetMode_BadToken_Rejected(string token)
    {
        var (sut, tcp) = Make("RPRT 0");

        var act = () => sut.SetModeAsync(token);

        await act.Should().ThrowAsync<ArgumentException>();
        await tcp.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-113: set_level sends the fraction in invariant culture and checks the acknowledgement")]
    public async Task SetPower_SendsInvariantFraction()
    {
        var (sut, tcp) = Make("RPRT 0");

        await sut.SetRfPowerFractionAsync(0.3);

        await tcp.Received(1).SendAsync(@"\set_level RFPOWER 0.3" + "\n", Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-113: the capability dump is read up to its closing RPRT line")]
    public async Task ReadCapabilities_ReadsUntilRprt()
    {
        var (sut, _) = Make(
            "Caps dump for model: 1",
            "Get level: RFPOWER(0.050000..1.000000/0.003922)",
            "Set level: RFPOWER(0.050000..1.000000/0.003922)",
            "Mode list: USB",
            "RPRT 0");

        var caps = await sut.ReadCapabilitiesAsync();

        caps.PowerSettable.Should().BeTrue();
        caps.Modes.Should().Equal("USB");
    }

    // ── Step 2 (FR-119): every level, function and list as whole tokens ──────

    [Fact(DisplayName = "FR-119: T-S1 RF, RFPOWER, RFPOWER_METER and RFPOWER_METER_WATTS are four names with their own ranges; the dB lists and functions are read")]
    public void ParseCapabilities_Step2_WholeTokens()
    {
        var caps = RigctldConnection.ParseCapabilities(new[]
        {
            "Get level: RF(0.000000..1.000000/0.01) RFPOWER(0.050000..1.000000/0.003922) RFPOWER_METER(0..1/0) RFPOWER_METER_WATTS(0..100/0) PREAMP(0..20/10) ATT(0..18/0) STRENGTH(0..60/0)",
            "Set level: RF(0.000000..0.800000/0.01) RFPOWER(0.050000..1.000000/0.003922)",
            "Get functions: NB NR",
            "Set functions: NB",
            "Preamp: 10dB 20dB",
            "Attenuator: 12dB",
        });

        caps.GetLevels["RF"].Max.Should().Be(1.0);
        caps.GetLevels["RFPOWER"].Min.Should().Be(0.05);
        caps.GetLevels["RFPOWER_METER"].Max.Should().Be(1.0);
        caps.GetLevels["RFPOWER_METER_WATTS"].Max.Should().Be(100.0);
        caps.SetLevels["RF"].Max.Should().Be(0.8, "the set range is read from the Set level line, not borrowed from the get line");
        caps.SetLevels.Should().NotContainKey("RFPOWER_METER");
        caps.GetFuncs.Should().Equal("NB", "NR");
        caps.SetFuncs.Should().Equal("NB");
        caps.PreampDb.Should().Equal(10, 20);
        caps.AttenuatorDb.Should().Equal(12);
        caps.Warnings.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-119: T-S1 a malformed level token makes only that control unsupported, with one warning; the dB list is independent of the level range")]
    public void ParseCapabilities_Malformed_OnlyThatControl()
    {
        var caps = RigctldConnection.ParseCapabilities(new[]
        {
            "Get level: PREAMP(0..20/10) ATT(0..18 AF(0.0..1.0/0.01)",
            "Attenuator: 10dB 20dB 30dB",
        });

        caps.GetLevels.Should().ContainKey("PREAMP").And.ContainKey("AF");
        caps.GetLevels.Should().NotContainKey("ATT");
        caps.Warnings.Should().ContainSingle().Which.Should().Contain("ATT");
        caps.AttenuatorDb.Should().Equal(10, 20, 30);
    }

    [Fact(DisplayName = "FR-119: T-S1 a malformed Preamp line leaves the preamp list empty with a warning and never throws")]
    public void ParseCapabilities_BadPreampLine_Warning()
    {
        var caps = RigctldConnection.ParseCapabilities(new[] { "Preamp: 10dB xyz" });

        caps.PreampDb.Should().BeEmpty();
        caps.Warnings.Should().ContainSingle();
    }

    [Fact(DisplayName = "FR-119: T-S1 get_func parses 0 and 1; set_func and set_level send the exact commands; a bad name is never sent")]
    public async Task LevelAndFuncCommands()
    {
        var (sut, tcp) = Make("1");
        (await sut.GetFuncAsync("NB")).Should().BeTrue();
        await tcp.Received(1).SendAsync(@"\get_func NB" + "\n", Arg.Any<CancellationToken>());

        var (sut2, tcp2) = Make("RPRT 0");
        await sut2.SetFuncAsync("NR", false);
        await tcp2.Received(1).SendAsync(@"\set_func NR 0" + "\n", Arg.Any<CancellationToken>());

        var (sut3, tcp3) = Make("RPRT 0");
        await sut3.SetLevelAsync("PREAMP", 10);
        await tcp3.Received(1).SendAsync(@"\set_level PREAMP 10" + "\n", Arg.Any<CancellationToken>());

        var (sut4, tcp4) = Make("RPRT 0");
        var act = () => sut4.SetLevelAsync("AF 1\n" + @"\set_ptt 1", 0.5);
        await act.Should().ThrowAsync<ArgumentException>();
        await tcp4.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
