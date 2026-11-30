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
}
