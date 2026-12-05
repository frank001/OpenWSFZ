using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenWSFZ.Rig;
using OpenWSFZ.Rig.Internal;
using Xunit;

namespace OpenWSFZ.Rig.Tests;

/// <summary>
/// Unit tests for <see cref="SerialCatConnection"/> (FR-031, FR-032).
/// A stub <see cref="ISerialPort"/> is injected so no real hardware is required.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SerialCatConnectionTests
{
    // ── ConnectAsync ─────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-032: ConnectAsync opens the port, sends FA; probe, and IsConnected becomes true")]
    public async Task ConnectAsync_RadioResponds_IsConnectedTrue()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA00014074000");
        var sut = new SerialCatConnection(port);

        await sut.ConnectAsync();

        port.Received(1).Open();
        port.Received(1).Write("FA;\r");   // probe was issued
        sut.IsConnected.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-032: ConnectAsync closes the port and throws TimeoutException when rig does not respond to probe")]
    public async Task ConnectAsync_RadioNotResponding_ClosesPortAndThrows()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(Arg.Any<string>()).Throws<TimeoutException>();
        var sut = new SerialCatConnection(port);

        var act = () => sut.ConnectAsync();

        await act.Should().ThrowAsync<TimeoutException>()
            .WithMessage("*no response to FA;*");
        port.Received(1).Close();   // port must be closed on probe timeout
    }

    [Fact(DisplayName = "FR-032: ConnectAsync primes digit width from probe response so SetDialFrequencyMhzAsync needs no prior GET")]
    public async Task ConnectAsync_ValidProbeResponse_PrimesFreqWidth()
    {
        // A 9-digit probe response should prime _freqWidth to 9 so that
        // the first SetDialFrequencyMhzAsync uses the correct width without
        // requiring a prior GetDialFrequencyMhzAsync call.
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA007074000");   // 9-digit probe: 7.074 MHz
        var sut = new SerialCatConnection(port);

        await sut.ConnectAsync();
        await sut.SetDialFrequencyMhzAsync(7.074);

        port.Received(1).Write("FA007074000;");   // 9-digit format, not 11-digit fallback
    }

    [Fact(DisplayName = "FR-032: ConnectAsync propagates UnauthorizedAccessException when port is in use")]
    public async Task ConnectAsync_PortInUse_Throws()
    {
        var port = Substitute.For<ISerialPort>();
        port.When(p => p.Open()).Throw<UnauthorizedAccessException>();
        var sut = new SerialCatConnection(port);

        var act = () => sut.ConnectAsync();

        await act.Should().ThrowAsync<UnauthorizedAccessException>();
        port.IsOpen.Returns(false);
        sut.IsConnected.Should().BeFalse();
    }

    // ── GetDialFrequencyMhzAsync ─────────────────────────────────────────────

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync parses FA00014074000; → 14.074 MHz")]
    public async Task GetDialFrequencyMhzAsync_ValidResponse_ReturnsMhz()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        // ReadTo(";") returns the string BEFORE the delimiter
        port.ReadTo(";").Returns("FA00014074000");
        var sut = new SerialCatConnection(port);

        var freq = await sut.GetDialFrequencyMhzAsync();

        freq.Should().BeApproximately(14.074, precision: 1e-9);
        port.Received(1).Write("FA;\r");
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync parses FA007074000; (9-digit) → 7.074 MHz")]
    public async Task GetDialFrequencyMhzAsync_NineDigitResponse_ReturnsMhz()
    {
        // Regression: some rig families return 9 Hz digits rather than 11.
        // FA007074000; was observed in the wild (7.074 MHz, 40 m FT8 dial).
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA007074000");
        var sut = new SerialCatConnection(port);

        var freq = await sut.GetDialFrequencyMhzAsync();

        freq.Should().BeApproximately(7.074, precision: 1e-9);
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync sends FA; with carriage-return terminator (required by some radio firmware)")]
    public async Task GetDialFrequencyMhzAsync_SendsCommandWithCarriageReturn()
    {
        // Regression guard: some radio firmware needs the \r terminator to flush and execute
        // the command.  Without it the rig buffers the bytes and never responds, causing a
        // 500 ms TimeoutException.  Other firmware sends a spurious ?; in response to the bare
        // \r, but that is cleared by the DiscardInBuffer() call at the start of the next poll
        // (F-003).  Do NOT remove the \r (regression observed 2026-06-07).
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA00014074000");
        var sut = new SerialCatConnection(port);

        await sut.GetDialFrequencyMhzAsync();

        port.Received(1).Write("FA;\r");
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync throws InvalidOperationException when rig returns ? (command error)")]
    public async Task GetDialFrequencyMhzAsync_RigCommandError_Throws()
    {
        // Regression: a stale ?; in the receive buffer (from a prior \r-induced error
        // response) caused an alternating success/failure pattern.
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("?");
        var sut = new SerialCatConnection(port);

        var act = () => sut.GetDialFrequencyMhzAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*'?'*");
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync throws InvalidOperationException on malformed response")]
    public async Task GetDialFrequencyMhzAsync_MalformedResponse_Throws()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("GARBAGE");
        var sut = new SerialCatConnection(port);

        var act = () => sut.GetDialFrequencyMhzAsync();

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*GARBAGE*");
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync throws InvalidOperationException when response does not start with FA")]
    public async Task GetDialFrequencyMhzAsync_WrongPrefix_Throws()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FB00014074000");   // wrong prefix
        var sut = new SerialCatConnection(port);

        var act = () => sut.GetDialFrequencyMhzAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "FR-032: GetDialFrequencyMhzAsync re-throws TimeoutException on read timeout")]
    public async Task GetDialFrequencyMhzAsync_ReadTimeout_ThrowsTimeoutException()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Throws<TimeoutException>();
        var sut = new SerialCatConnection(port);

        var act = () => sut.GetDialFrequencyMhzAsync();

        await act.Should().ThrowAsync<TimeoutException>();
    }

    // ── DisconnectAsync / Dispose ─────────────────────────────────────────────

    [Fact(DisplayName = "FR-032: DisconnectAsync closes the port and IsConnected becomes false")]
    public async Task DisconnectAsync_ClosesPort()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        var sut = new SerialCatConnection(port);

        await sut.DisconnectAsync();

        port.Received(1).Close();
    }

    [Fact(DisplayName = "FR-032: Dispose closes and disposes the port")]
    public void Dispose_ClosesAndDisposesPort()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        var sut = new SerialCatConnection(port);

        sut.Dispose();

        port.Received(1).Close();
        port.Received(1).Dispose();
    }

    // ── SetDialFrequencyMhzAsync (FR-045) ─────────────────────────────────────

    [Theory(DisplayName = "FR-045: SetDialFrequencyMhzAsync writes correct FA set command")]
    [InlineData(7.074,  "FA00007074000;")]
    [InlineData(14.074, "FA00014074000;")]
    [InlineData(0.001,  "FA00000001000;")]
    public async Task SetDialFrequencyMhzAsync_WritesCorrectCommand(double freqMHz, string expected)
    {
        var port = Substitute.For<ISerialPort>();
        var sut  = new SerialCatConnection(port);

        await sut.SetDialFrequencyMhzAsync(freqMHz);

        port.Received(1).Write(expected);
    }

    // ── Self-calibrating digit width (p20) ───────────────────────────────────

    [Fact(DisplayName = "p20: SetDialFrequencyMhzAsync uses 11-digit fallback before first GET")]
    public async Task SetDialFrequencyMhzAsync_BeforeFirstGet_UsesElevenDigitFallback()
    {
        // No GetDialFrequencyMhzAsync has been called — _freqWidth is still 0.
        var port = Substitute.For<ISerialPort>();
        var sut  = new SerialCatConnection(port);

        await sut.SetDialFrequencyMhzAsync(14.074);

        port.Received(1).Write("FA00014074000;");
    }

    [Fact(DisplayName = "p20: SetDialFrequencyMhzAsync uses 9-digit width after 9-digit GET response")]
    public async Task SetDialFrequencyMhzAsync_AfterNineDigitGet_WritesNineDigitCommand()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA007074000");   // 9-digit: 7.074 MHz
        var sut = new SerialCatConnection(port);

        await sut.GetDialFrequencyMhzAsync();           // calibrates to 9 digits
        await sut.SetDialFrequencyMhzAsync(7.074);

        port.Received(1).Write("FA007074000;");
    }

    [Fact(DisplayName = "p20: SetDialFrequencyMhzAsync uses 11-digit width after 11-digit GET response")]
    public async Task SetDialFrequencyMhzAsync_AfterElevenDigitGet_WritesElevenDigitCommand()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA00014074000");   // 11-digit: 14.074 MHz
        var sut = new SerialCatConnection(port);

        await sut.GetDialFrequencyMhzAsync();            // calibrates to 11 digits
        await sut.SetDialFrequencyMhzAsync(14.074);

        port.Received(1).Write("FA00014074000;");
    }

    [Fact(DisplayName = "p20: Digit width discovered from first GET is stable across subsequent GETs")]
    public async Task GetDialFrequencyMhzAsync_WidthStableAcrossSubsequentGets()
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA007074000");   // 9-digit
        var sut = new SerialCatConnection(port);

        // Two successive GETs — only the first should set _freqWidth.
        await sut.GetDialFrequencyMhzAsync();
        await sut.GetDialFrequencyMhzAsync();

        // SET must still use the 9-digit width, not reset or change after the second GET.
        await sut.SetDialFrequencyMhzAsync(7.074);

        port.Received(1).Write("FA007074000;");
    }


    // ── Buffer-flush guard (F-003) ────────────────────────────────────────────

    [Fact(DisplayName = "F-003: GetDialFrequencyMhzAsync discards the receive buffer before writing FA; (prevents stale-response pollution)")]
    public async Task GetDialFrequencyMhzAsync_DiscardsInBufferBeforeWritingCommand()
    {
        // Arrange — track call order via side-effects.
        var port      = Substitute.For<ISerialPort>();
        var callOrder = new List<string>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns("FA00014074000");
        port.When(p => p.DiscardInBuffer()).Do(_ => callOrder.Add("discard"));
        port.When(p => p.Write(Arg.Any<string>())).Do(_ => callOrder.Add("write"));

        var sut = new SerialCatConnection(port);

        // Act
        await sut.GetDialFrequencyMhzAsync();

        // Assert — exactly one discard, and it must precede the write.
        port.Received(1).DiscardInBuffer();
        callOrder.Should().Equal(
            new[] { "discard", "write" },
            because: "the receive buffer must be flushed before the FA; query is sent " +
                     "so that any rig response to a preceding SetDialFrequencyMhzAsync call " +
                     "does not pollute the read that follows (F-003)");
    }

    [Fact(DisplayName = "FR-045: SetDialFrequencyMhzAsync does not read back a confirmation")]
    public async Task SetDialFrequencyMhzAsync_DoesNotReadBack()
    {
        var port = Substitute.For<ISerialPort>();
        var sut  = new SerialCatConnection(port);

        await sut.SetDialFrequencyMhzAsync(14.074);

        // ReadTo must never be called — the method is fire-and-forget.
        port.DidNotReceive().ReadTo(Arg.Any<string>());
    }

    // ── SetPttAsync (FR-056, FR-135) ──────────────────────────────────────────
    // The command set comes from the probe reply. SerialCatPttTests holds the full table.

    private static async Task<(ISerialPort Port, SerialCatConnection Sut)> ConnectedAsync(
        string probe, string pttReply = "TX0")
    {
        var port = Substitute.For<ISerialPort>();
        port.IsOpen.Returns(true);
        port.ReadTo(";").Returns(probe, pttReply);
        var sut = new SerialCatConnection(port);
        await sut.ConnectAsync();
        port.ClearReceivedCalls();
        return (port, sut);
    }

    [Fact(DisplayName = "FR-135: SetPttAsync(true) writes TX1; on a 9-digit radio, and TX; on an 11-digit one")]
    public async Task SetPttAsync_True_WritesTheKeyCommandOfThatRadio()
    {
        var (nine, nineSut) = await ConnectedAsync("FA014074000", "TX1");
        await nineSut.SetPttAsync(true);
        nine.Received(1).Write("TX1;");

        var (eleven, elevenSut) = await ConnectedAsync("FA00014074000");
        await elevenSut.SetPttAsync(true);
        eleven.Received(1).Write("TX;");
        eleven.DidNotReceive().Write("TX1;");
    }

    [Fact(DisplayName = "FR-135: SetPttAsync(false) writes TX0; on a 9-digit radio, and RX; on an 11-digit one")]
    public async Task SetPttAsync_False_WritesTheUnkeyCommandOfThatRadio()
    {
        var (nine, nineSut) = await ConnectedAsync("FA014074000");
        await nineSut.SetPttAsync(false);
        nine.Received(1).Write("TX0;");
        nine.DidNotReceive().Write("RX;");

        var (eleven, elevenSut) = await ConnectedAsync("FA00014074000");
        await elevenSut.SetPttAsync(false);
        eleven.Received(1).Write("RX;");
        eleven.DidNotReceive().Write("TX0;");
    }

    [Fact(DisplayName = "FR-135: SetPttAsync reads the state back on a 9-digit radio only")]
    public async Task SetPttAsync_ReadsBackOnNineDigitsOnly()
    {
        var (nine, nineSut) = await ConnectedAsync("FA014074000", "TX1");
        await nineSut.SetPttAsync(true);
        nine.Received(1).ReadTo(";");

        var (eleven, elevenSut) = await ConnectedAsync("FA00014074000");
        await elevenSut.SetPttAsync(true);
        await elevenSut.SetPttAsync(false);
        eleven.DidNotReceive().ReadTo(Arg.Any<string>());
    }
}
