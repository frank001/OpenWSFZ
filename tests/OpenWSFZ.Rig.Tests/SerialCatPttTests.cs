using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Rig;
using OpenWSFZ.Rig.Internal;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Rig.Tests;

/// <summary><see cref="ScriptedCatRadio"/> as the serial port of a <see cref="SerialCatConnection"/>.</summary>
internal sealed class ScriptedPort(ScriptedCatRadio radio) : ISerialPort
{
    public bool IsOpen      => radio.IsOpen;
    public int  ReadTimeout { get; set; }
    public bool RtsEnable   { get; set; }
    public bool DtrEnable   { get; set; }
    public void Open()                  => radio.Open();
    public void Close()                 => radio.Close();
    public void Write(string text)      => radio.Write(text);
    public string ReadTo(string value)  => radio.ReadTo(value);
    public void DiscardInBuffer()       => radio.DiscardInBuffer();
    public void Dispose()               { }
}

/// <summary>
/// Serial CAT PTT (FR-135; spec T3, T5 to T8, K1, K2) and the probe's validity (FR-136, T4).
/// The bytes written are asserted exactly: in the 11-digit set <c>TX0;</c> and <c>TX1;</c> key.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SerialCatPttTests
{
    private const string Nine   = "FA014074000";     // 9 digits
    private const string Eleven = "FA00014074000";   // 11 digits
    private const string Eight  = "FA14074000";      // 8 digits
    private const string Ten    = "FA0014074000";    // 10 digits

    private static async Task<(ScriptedCatRadio Radio, SerialCatConnection Sut)> ConnectAsync(string probe)
    {
        var radio = new ScriptedCatRadio { FrequencyReply = probe };
        var sut   = new SerialCatConnection(new ScriptedPort(radio), time: new AutoAdvanceClock());
        await sut.ConnectAsync();
        radio.ClearWritten();
        return (radio, sut);
    }

    private static void Replies(ScriptedCatRadio radio, params string?[] replies)
    {
        foreach (var reply in replies) radio.PttReplies.Enqueue(reply);
    }

    // ── T3: the command set comes from the probe's digit count ────────────────

    [Theory(DisplayName = "FR-135: T3: the probe's digit count picks the command set and frequency read still works")]
    [InlineData(Nine,   "TX1;|TX;")]
    [InlineData(Eleven, "TX;")]
    [InlineData(Eight,  "")]
    [InlineData(Ten,    "")]
    public async Task CommandSet_FromProbeDigits(string probe, string expectedKeyBytes)
    {
        var (radio, sut) = await ConnectAsync(probe);
        Replies(radio, "TX1");

        (await sut.GetDialFrequencyMhzAsync()).Should().BeApproximately(14.074, 1e-9);

        var act = () => sut.SetPttAsync(true);
        if (expectedKeyBytes.Length == 0)
            (await act.Should().ThrowAsync<PttRefusedException>()).Which.Reason.Should().Be("cat-ptt-unsupported");
        else
            await act.Should().NotThrowAsync();

        radio.PttWritten.Should().Equal(expectedKeyBytes.Split('|', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory(DisplayName = "FR-135: T3: an unsupported width writes no PTT byte on release and frequency set still works")]
    [InlineData(Eight, "FA14074000;")]
    [InlineData(Ten,   "FA0014074000;")]
    public async Task UnsupportedWidth_ReleaseWritesNothing(string probe, string expectedSet)
    {
        var (radio, sut) = await ConnectAsync(probe);

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.NotSupported);
        radio.Written.Should().BeEmpty();

        await sut.SetDialFrequencyMhzAsync(14.074);
        radio.Written.Should().Equal(expectedSet);
    }

    [Fact(DisplayName = "FR-135: T3: a connection that never probed writes no PTT byte")]
    public async Task NeverProbed_WritesNothing()
    {
        var radio = new ScriptedCatRadio();
        radio.Open();
        var sut = new SerialCatConnection(new ScriptedPort(radio));

        await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>();
        await sut.SetPttAsync(false);

        radio.Written.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-135: T3: a later poll reply of another width does not change the command set")]
    public async Task LaterPollWidth_DoesNotChangeTheSet()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.FrequencyReply = Eleven;
        await sut.GetDialFrequencyMhzAsync();
        radio.FrequencyReply = Nine;   // the fake takes its width from this; the connection must not have
        radio.ClearWritten();
        Replies(radio, "TX1", "TX0");

        await sut.SetPttAsync(true);
        await sut.SetPttAsync(false);

        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;", "TX;");
    }

    // ── T4: only a frequency reply connects ──────────────────────────────────

    [Theory(DisplayName = "FR-136: T4: a probe reply that is not a frequency reply fails the connect and closes the port")]
    [InlineData("XY1")]
    [InlineData("FA12A")]
    [InlineData("FA1234567")]       // 7 digits
    [InlineData("FA123456789012")]  // 12 digits
    [InlineData("FA 14074000")]
    [InlineData("FA-14074000")]
    public async Task Probe_NotAFrequency_Throws(string reply)
    {
        var radio = new ScriptedCatRadio { FrequencyReply = reply };
        var sut   = new SerialCatConnection(new ScriptedPort(radio));

        await FluentActions.Awaiting(() => sut.ConnectAsync())
            .Should().ThrowAsync<CatReplyException>().WithMessage("*not with a frequency reply*");
        sut.IsConnected.Should().BeFalse();
    }

    [Theory(DisplayName = "FR-136: T4: only ? or empty replies to the probe are skipped and end in a timeout")]
    [InlineData("?")]
    [InlineData("")]
    public async Task Probe_OnlyNoise_Timeout(string reply)
    {
        var sut = new SerialCatConnection(new ScriptedPort(new ScriptedCatRadio { FrequencyReply = reply }));

        await FluentActions.Awaiting(() => sut.ConnectAsync()).Should().ThrowAsync<TimeoutException>();
        sut.IsConnected.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-136: T4: no probe reply is a timeout, as before")]
    public async Task Probe_Silence_Timeout()
    {
        var sut = new SerialCatConnection(new ScriptedPort(new ScriptedCatRadio { FrequencyReply = null }));

        await FluentActions.Awaiting(() => sut.ConnectAsync()).Should().ThrowAsync<TimeoutException>();
        sut.IsConnected.Should().BeFalse();
    }

    // ── T5, T6: the 9-digit key ──────────────────────────────────────────────

    [Theory(DisplayName = "FR-135: T5: a 9-digit key writes TX1; then TX; and is confirmed by TX1 or TX2")]
    [InlineData("TX1")]
    [InlineData("TX2")]
    public async Task NineDigit_KeyConfirmed(string reply)
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, reply);

        (await sut.SetPttReportedAsync(true)).Should().Be(PttOutcome.Confirmed);

        radio.PttWritten.Should().Equal("TX1;", "TX;");
    }

    [Theory(DisplayName = "FR-135: T6: a key that is not confirmed writes TX0; and is refused")]
    [InlineData("TX0")]
    [InlineData("?")]
    [InlineData("TX11")]
    [InlineData(null)]   // timeout
    public async Task NineDigit_KeyNotConfirmed(string? reply)
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, reply);

        (await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be("ptt-not-confirmed");

        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;");
    }

    [Fact(DisplayName = "FR-135: T6 (K1): a token cancelled during the read still writes TX0; even though TX1 was read")]
    public async Task NineDigit_CancelledDuringRead_Unkeys()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, "TX1");
        using var cts = new CancellationTokenSource();
        radio.DuringPttRead = cts.Cancel;

        await FluentActions.Awaiting(() => sut.SetPttAsync(true, cts.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;");
    }

    [Fact(DisplayName = "FR-135: T6 (K1): an I/O error on the read still writes TX0; before it leaves")]
    public async Task NineDigit_IoErrorOnRead_Unkeys()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.PttReadThrows = new IOException("device removed");

        await FluentActions.Awaiting(() => sut.SetPttAsync(true))
            .Should().ThrowAsync<IOException>().WithMessage("device removed");

        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;");
    }

    [Fact(DisplayName = "FR-135: T6 (K1): a failing write of the read query still writes TX0;")]
    public async Task NineDigit_QueryWriteFails_Unkeys()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.WriteThrows = text => text == ScriptedCatRadio.PttQuery ? new IOException("write failed") : null;

        await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<IOException>();

        radio.PttWritten.Should().Equal("TX1;", "TX0;");
    }

    [Fact(DisplayName = "FR-135: K1: when the unkey after a failed key cannot be written the original failure is reported")]
    public async Task NineDigit_UnkeyAlsoFails_OriginalExceptionLeaves()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, "TX0");
        radio.WriteThrows = text => text == "TX0;" ? new IOException("gone") : null;

        (await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be("ptt-not-confirmed");
    }

    [Fact(DisplayName = "FR-135: a token cancelled before the key writes nothing")]
    public async Task CancelledBeforeKey_WritesNothing()
    {
        var (radio, sut) = await ConnectAsync(Nine);

        await FluentActions.Awaiting(() => sut.SetPttAsync(true, new CancellationToken(canceled: true)))
            .Should().ThrowAsync<OperationCanceledException>();

        radio.Written.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-135: K2: a stale TX1 left in the input buffer does not confirm a key the radio refused")]
    public async Task NineDigit_StaleReply_DoesNotConfirm()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.LeaveStaleReply("TX1");
        Replies(radio, "TX0");

        await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>();

        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;");
    }

    // ── T7, T26: the 9-digit release and its read-back window ─────────────────

    private const int ReadsInAWindow = 11;   // at once, then every 100 ms up to 1000 ms

    private sealed class ReleaseLog : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
            => Entries.Add((level, format(state, ex)));
    }

    /// <summary>Connects a 9-digit radio that answers successive reads with <paramref name="replies"/>, the last one repeating.</summary>
    private static async Task<(ScriptedCatRadio Radio, SerialCatConnection Sut, AutoAdvanceClock Clock, ReleaseLog Log)>
        ReleasingAsync(params string?[] replies)
    {
        var radio = new ScriptedCatRadio { FrequencyReply = Nine };
        var clock = new AutoAdvanceClock();
        var log   = new ReleaseLog();
        var sut   = new SerialCatConnection(new ScriptedPort(radio), log, clock);
        await sut.ConnectAsync();
        radio.ClearWritten();
        Replies(radio, replies);
        Replies(radio, Enumerable.Repeat(replies[^1], 2 * ReadsInAWindow).ToArray());
        return (radio, sut, clock, log);
    }

    private static int Unkeys(ScriptedCatRadio radio) => radio.PttWritten.Count(w => w == "TX0;");
    private static int Reads(ScriptedCatRadio radio)  => radio.PttWritten.Count(w => w == "TX;");

    [Fact(DisplayName = "FR-135: T26: TX2, TX2, TX0 is a confirmed release with no warning, and the time is logged")]
    public async Task Release_RadioSlowToComeBack_Confirmed()
    {
        var (radio, sut, _, log) = await ReleasingAsync("TX2", "TX2", "TX0");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.Confirmed);

        radio.PttWritten.Should().Equal("TX0;", "TX;", "TX;", "TX;");
        log.Entries.Should().Contain((LogLevel.Information, "Serial CAT: PTT release confirmed after 200 ms."));
        log.Entries.Should().NotContain(e => e.Level >= LogLevel.Warning);
    }

    [Fact(DisplayName = "FR-135: T26: TX0 at the first read confirms at once")]
    public async Task Release_Immediate_Confirmed()
    {
        var (radio, sut, clock, _) = await ReleasingAsync("TX0");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.Confirmed);

        radio.PttWritten.Should().Equal("TX0;", "TX;");
        clock.Elapsed.Should().Be(TimeSpan.Zero);
    }

    [Fact(DisplayName = "FR-135: T26: TX2 for the whole window is waited on, then warned about at 1000 ms; no extra unkey")]
    public async Task Release_Tx2Throughout_Warning()
    {
        var (radio, sut, clock, log) = await ReleasingAsync("TX2");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.TransmittingByItself);

        clock.Elapsed.Should().Be(TimeSpan.FromMilliseconds(1000));
        Reads(radio).Should().Be(ReadsInAWindow);
        Unkeys(radio).Should().Be(1);
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
        log.Entries.Should().NotContain(e => e.Level == LogLevel.Error);
    }

    [Theory(DisplayName = "FR-135: T26: a first TX1, silence or nonsense gets exactly one more TX0; and TX0 then confirms")]
    [InlineData("TX1")]
    [InlineData(null)]
    [InlineData("XY")]
    [InlineData("?")]
    public async Task Release_OneRepeat_ThenConfirmed(string? first)
    {
        var (radio, sut, _, _) = await ReleasingAsync(first, "TX0");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.Confirmed);

        radio.PttWritten.Should().Equal("TX0;", "TX;", "TX0;", "TX;");
    }

    [Theory(DisplayName = "FR-135: T26: TX1 or no usable answer for the whole window: one extra TX0; only, then the Error")]
    [InlineData("TX1")]
    [InlineData(null)]
    [InlineData("XY")]
    public async Task Release_NeverConfirmed_Error(string? reply)
    {
        var (radio, sut, clock, log) = await ReleasingAsync(reply);

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.StillTransmitting);

        clock.Elapsed.Should().Be(TimeSpan.FromMilliseconds(1000));
        Reads(radio).Should().Be(ReadsInAWindow);
        Unkeys(radio).Should().Be(2);
        log.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error);
        radio.PttWritten.Should().OnlyContain(w => w == "TX0;" || w == "TX;");
    }

    [Fact(DisplayName = "FR-135: T26: TX1 and then TX2 to the end: the last read decides (warning)")]
    public async Task Release_LastReadDecides()
    {
        var (radio, sut, _, _) = await ReleasingAsync("TX1", "TX2");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.TransmittingByItself);
        Unkeys(radio).Should().Be(2);
    }

    [Fact(DisplayName = "FR-135: T24: an I/O error on every read-back does not throw, retries the unkey once and reports still transmitting")]
    public async Task NineDigit_ReleaseReadIoError_DoesNotThrow()
    {
        var (radio, sut, _, _) = await ReleasingAsync("TX0");
        radio.PttReadThrows = new IOException("device removed");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.StillTransmitting);

        Unkeys(radio).Should().Be(2);
    }

    [Fact(DisplayName = "FR-135: T26: a failed second unkey write ends the release without throwing")]
    public async Task Release_RepeatWriteFails_DoesNotThrow()
    {
        var (radio, sut, _, _) = await ReleasingAsync("TX1");
        var unkeys = 0;
        radio.WriteThrows = text => text == "TX0;" && ++unkeys == 2 ? new IOException("gone") : null;

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.StillTransmitting);
    }

    [Fact(DisplayName = "FR-135: T7: a release ignores a cancelled token")]
    public async Task Release_IgnoresCancellation()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, "TX0");

        await sut.SetPttAsync(false, new CancellationToken(canceled: true));

        radio.PttWritten[0].Should().Be("TX0;");
    }

    [Fact(DisplayName = "FR-135: T7: only a failed unkey write throws from a release")]
    public async Task Release_UnkeyWriteFails_Throws()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.WriteThrows = _ => new IOException("port gone");

        await FluentActions.Awaiting(() => sut.SetPttAsync(false)).Should().ThrowAsync<IOException>();
    }

    // ── T21 to T23: no carriage return, and late noise ────────────────────────

    [Theory(DisplayName = "FR-135: T21: no byte after the semicolon on the probe, the poll, the read or any set")]
    [InlineData(Nine)]
    [InlineData(Eleven)]
    public async Task NoCommandCarriesAnythingAfterTheSemicolon(string probe)
    {
        var radio = new ScriptedCatRadio { FrequencyReply = probe };
        var sut   = new SerialCatConnection(new ScriptedPort(radio));
        Replies(radio, "TX1", "TX0");

        await sut.ConnectAsync();
        await sut.GetDialFrequencyMhzAsync();
        await sut.SetDialFrequencyMhzAsync(14.074);
        await sut.SetPttAsync(true);
        await sut.SetPttAsync(false);

        radio.Written.Should().NotBeEmpty().And.OnlyContain(w => w.EndsWith(';') && !w.Contains('\r'));
    }

    [Fact(DisplayName = "FR-135: T22: the fake radio loses the command after a carriage return, as the probe showed (control)")]
    public void FakeRadio_SwallowsAfterCarriageReturn()
    {
        var radio = new ScriptedCatRadio();
        radio.Open();

        radio.Write("TX;\r");
        radio.Write("TX0;");

        radio.Swallowed.Should().Equal("TX0;");
    }

    [Fact(DisplayName = "FR-135: T22: unkey, read, poll, key, read, release against that radio loses no command")]
    public async Task WholeSequence_LosesNoCommand()
    {
        var (radio, sut) = await ConnectAsync(Nine);
        Replies(radio, "TX0", "TX1", "TX0");

        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.Confirmed);
        await sut.GetDialFrequencyMhzAsync();
        (await sut.SetPttReportedAsync(true)).Should().Be(PttOutcome.Confirmed);
        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.Confirmed);

        radio.Swallowed.Should().BeEmpty();
        radio.PttWritten.Should().Equal("TX0;", "TX;", "TX1;", "TX;", "TX0;", "TX;");
    }

    [Theory(DisplayName = "FR-135: T23: a late ?; or empty reply before a valid one is skipped by the poll and the read")]
    [InlineData("?")]
    [InlineData("")]
    public async Task LateNoise_Skipped(string noise)
    {
        var (radio, sut) = await ConnectAsync(Nine);

        radio.NoiseBeforeNextReply.Enqueue(noise);
        (await sut.GetDialFrequencyMhzAsync()).Should().BeApproximately(14.074, 1e-9);

        radio.NoiseBeforeNextReply.Enqueue(noise);
        Replies(radio, "TX1");
        (await sut.SetPttReportedAsync(true)).Should().Be(PttOutcome.Confirmed);
    }

    [Theory(DisplayName = "FR-135: T23: a skipped reply confirms nothing")]
    [InlineData("TX0")]
    [InlineData(null)]
    public async Task LateNoise_NeverConfirms(string? reply)
    {
        var (radio, sut) = await ConnectAsync(Nine);
        radio.NoiseBeforeNextReply.Enqueue("?");
        Replies(radio, reply);

        (await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be("ptt-not-confirmed");
        radio.PttWritten.Should().Equal("TX1;", "TX;", "TX0;");
    }

    // ── T8: the 11-digit set ─────────────────────────────────────────────────

    [Fact(DisplayName = "FR-135: T8: an 11-digit radio gets TX; then RX; with no read and the key is not confirmed")]
    public async Task ElevenDigit_KeyAndRelease()
    {
        var (radio, sut) = await ConnectAsync(Eleven);

        (await sut.SetPttReportedAsync(true)).Should().Be(PttOutcome.SentUnconfirmed);
        (await sut.SetPttReportedAsync(false)).Should().Be(PttOutcome.SentUnconfirmed);

        radio.Written.Should().Equal("TX;", "RX;");
    }

    [Fact(DisplayName = "FR-135: K1: an 11-digit key whose write throws is followed by RX;")]
    public async Task ElevenDigit_KeyWriteThrows_Unkeys()
    {
        var (radio, sut) = await ConnectAsync(Eleven);
        radio.WriteThrows = text => text == "TX;" ? new IOException("write failed") : null;

        await FluentActions.Awaiting(() => sut.SetPttAsync(true)).Should().ThrowAsync<IOException>();

        radio.Written.Should().Equal("RX;");
    }
}
