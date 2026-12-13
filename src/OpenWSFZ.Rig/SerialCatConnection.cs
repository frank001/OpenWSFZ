using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Rig.Internal;

namespace OpenWSFZ.Rig;

/// <summary>
/// Implements <see cref="IRadioConnection"/> using a direct serial port and the serial CAT
/// command set (FR-031, FR-032, FR-045, FR-135).
///
/// <para>
/// Constructable from a port name and baud rate.  All serial I/O uses a 500 ms
/// <c>ReadTimeout</c>.
/// </para>
///
/// <para>
/// No command carries a carriage return or any byte after its <c>;</c>: a radio may treat it as
/// a command of its own and lose the command written next, an unkey included (FR-135).  A reply
/// that is empty or a lone <c>?</c> is skipped within the same read deadline.
/// </para>
///
/// <para>
/// Frequency query (<see cref="GetDialFrequencyMhzAsync"/>): sends <c>FA;</c> and reads the
/// response up to the <c>;</c> delimiter.  The response must start with <c>FA</c> followed by
/// 8–11 decimal Hz digits.
/// Example: <c>FA00014074000;</c> (11-digit) or <c>FA007074000;</c> (9-digit) → 7.074 MHz.
/// The receive buffer is flushed via <c>DiscardInBuffer</c> before each query to
/// clear any transient rig response from a preceding set command.
/// On the first successful response the digit count is recorded in <see cref="_freqWidth"/>
/// and used by all subsequent <see cref="SetDialFrequencyMhzAsync"/> calls.
/// </para>
///
/// <para>
/// Frequency set (<see cref="SetDialFrequencyMhzAsync"/>): sends
/// <c>FA&lt;Hz&gt;;</c> with the Hz value zero-padded to the rig's native digit width
/// (self-calibrated from the first successful query response; falls back to 11 digits
/// until the first poll completes) (FR-045).  No read-back is performed; any rig
/// response is cleared by the next <c>GetDialFrequencyMhzAsync</c> call.
/// </para>
///
/// <para>
/// PTT (<see cref="SetPttReportedAsync"/>): the command set is fixed for the life of this
/// object by the digit count of its own validated connect probe, and by nothing else:
/// </para>
/// <list type="table">
///   <item><term>9 digits</term><description><c>TX1;</c> keys, <c>TX0;</c> unkeys, <c>TX;</c>
///   reads the state back (<c>TXn;</c>); after an unkey it is read until the radio says
///   <c>TX0;</c>, for up to a second.</description></item>
///   <item><term>11 digits</term><description><c>TX;</c> keys, <c>RX;</c> unkeys, no read-back.
///   (In this set <c>TX0;</c> and <c>TX1;</c> <b>key</b>, so the two sets are never mixed.)</description></item>
///   <item><term>8 or 10 digits, or no probe</term><description>no PTT byte is ever written.</description></item>
/// </list>
/// </summary>
public sealed class SerialCatConnection : IRadioConnection, IPttReportingConnection, IDisposable
{
    private const int    ReadTimeoutMs    = 500;
    private const int    DefaultFreqWidth = 11;
    private const int    MinFreqDigits    = 8;
    private const int    MaxFreqDigits    = 11;
    private const string CatCommand       = "FA;";
    private const string ResponseDelim    = ";";

    // How long a release waits for the radio to come back to receive, and how often it asks
    // (FR-135). Decision values, not measured: the logged "confirmed after N ms" will show.
    private const int ReleaseWindowMs    = 1000;
    private const int ReleaseReadEveryMs = 100;

    /// <summary>Which PTT commands this connection may write; decided by the probe only.</summary>
    private enum PttCommandSet
    {
        None,
        NineDigit,
        ElevenDigit,
    }

    // 9-digit family.
    private const string NineKeyCommand   = "TX1;";
    private const string NineUnkeyCommand = "TX0;";
    private const string NineReadCommand  = "TX;";
    private const string NineUnkeyed      = "TX0";   // replies as ReadTo(";") returns them
    private const string NineKeyedByCat   = "TX1";
    private const string NineKeyedByRadio = "TX2";

    // 11-digit family.
    private const string ElevenKeyCommand   = "TX;";
    private const string ElevenUnkeyCommand = "RX;";

    // Written only by ConnectAsync, from the validated probe reply (FR-135).
    private volatile PttCommandSet _pttSet = PttCommandSet.None;

    private readonly ISerialPort _port;
    private readonly ILogger?    _logger;
    private readonly TimeProvider _time;

    // Rig's native FA command digit width, discovered on the first successful GET.
    // Written exactly once (0 → measured value); read-only after that.
    // volatile ensures the poll-loop write is immediately visible to the HTTP-request thread.
    private volatile int _freqWidth = 0;

    // ── Public constructor (production use) ───────────────────────────────────

    /// <summary>
    /// Creates a <see cref="SerialCatConnection"/> that will use the given serial port.
    /// </summary>
    /// <param name="portName">OS serial port name (e.g. <c>COM6</c>, <c>/dev/ttyUSB0</c>).</param>
    /// <param name="baudRate">Baud rate (e.g. <c>9600</c>).</param>
    /// <param name="logger">Optional logger; serial I/O bytes are emitted at <c>Debug</c> level.</param>
    public SerialCatConnection(string portName, int baudRate, ILogger<SerialCatConnection>? logger = null)
        : this(new SerialPortWrapper(portName, baudRate), logger) { }

    // ── Internal constructor (test use) ──────────────────────────────────────

    /// <summary>
    /// Creates a <see cref="SerialCatConnection"/> backed by the supplied
    /// <paramref name="serialPort"/> abstraction.  Used by unit tests.
    /// </summary>
    internal SerialCatConnection(ISerialPort serialPort, ILogger? logger = null, TimeProvider? time = null)
    {
        _time             = time ?? TimeProvider.System;
        _port             = serialPort;
        _port.ReadTimeout = ReadTimeoutMs;
        _logger           = logger;
    }

    // ── IRadioConnection ─────────────────────────────────────────────────────

    /// <inheritdoc/>
    public bool IsConnected => _port.IsOpen;

    /// <summary>
    /// Opens the serial port (8N1, 500 ms read timeout) and probes the rig with
    /// an <c>FA;</c> command. Only a valid frequency reply counts (FR-136); its digit count also
    /// fixes the PTT command set of this connection (FR-135).
    /// </summary>
    /// <remarks>
    /// Opening a serial port succeeds even when the radio is powered off — the
    /// USB-Serial adapter answers for the OS.  The probe distinguishes "port open"
    /// from "radio connected": on any failure the port is closed before the exception
    /// leaves, so the caller sees a connection failure and not an open-but-deaf port.
    ///
    /// The probe reply also primes <c>_freqWidth</c> so
    /// <see cref="SetDialFrequencyMhzAsync"/> uses the correct digit width from the
    /// very first call, without waiting for the first poll cycle.
    /// </remarks>
    /// <exception cref="UnauthorizedAccessException">
    /// The port is already open by another application.
    /// </exception>
    /// <exception cref="System.IO.IOException">
    /// The port does not exist or cannot be opened.
    /// </exception>
    /// <exception cref="TimeoutException">
    /// The port opened but the rig did not respond to the <c>FA;</c> probe within
    /// 500 ms — there is no radio on this port.
    /// </exception>
    /// <exception cref="CatReplyException">
    /// The port answered, but not with a frequency reply.
    /// </exception>
    public Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        _pttSet = PttCommandSet.None;
        _port.Open();

        try
        {
            _port.DiscardInBuffer();
            _port.Write(CatCommand);
            var raw = ReadReply("FA;");

            _logger?.LogDebug("Serial CAT PROBE: raw response '{Raw}'", raw);

            if (!TryParseFrequency(raw, out _, out var digitCount))
                throw new CatReplyException(
                    $"Serial CAT: the port answered, but not with a frequency reply (raw='{raw}').");

            // Prime _freqWidth from the probe response (written once; idempotent thereafter).
            if (_freqWidth == 0) _freqWidth = digitCount;

            _pttSet = digitCount switch
            {
                9  => PttCommandSet.NineDigit,
                11 => PttCommandSet.ElevenDigit,
                _  => PttCommandSet.None,
            };
        }
        catch
        {
            // Close the port so IsConnected returns false.
            try { _port.Close(); } catch { /* best-effort */ }
            throw;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends <c>FA;</c>, reads the response until <c>;</c>, validates the
    /// format, and returns VFO-A frequency in MHz.
    /// On the first successful call the digit count is recorded for use by
    /// <see cref="SetDialFrequencyMhzAsync"/>.
    /// </summary>
    /// <exception cref="CatReplyException">
    /// The response does not start with <c>FA</c>, or its digit count is outside 8–11.
    /// </exception>
    /// <exception cref="TimeoutException">
    /// No response arrived within 500 ms.
    /// </exception>
    public Task<double> GetDialFrequencyMhzAsync(CancellationToken cancellationToken = default)
    {
        // Discard any stale data in the receive buffer before issuing the query.
        // This drains any response the rig left from a preceding SetDialFrequencyMhzAsync
        // call (e.g. a "?;" error acknowledgement), which would otherwise be read in
        // place of the FA; response and cause a spurious InvalidOperationException (F-003).
        _port.DiscardInBuffer();

        _port.Write(CatCommand);
        var raw = ReadReply("FA;");

        _logger?.LogDebug("Serial CAT GET: raw response '{Raw}'", raw);

        // ReadTo returns everything BEFORE the delimiter, so raw = "FA00014074000" (11-digit)
        // or "FA007074000" (9-digit — some rig families use fewer leading digits).
        if (!TryParseFrequency(raw, out var hz, out var digitCount))
        {
            throw new CatReplyException(
                $"Serial CAT: unexpected FA; response (raw='{raw}'). " +
                "Expected format: FA<8–11 digit Hz>;");
        }

        // Self-calibrate: record the rig's native digit width on the first successful
        // response so SetDialFrequencyMhzAsync can use the correct zero-pad width.
        // Written only once (0 → measured value); idempotent for subsequent calls
        // because the condition is false once _freqWidth is non-zero (D2, D4).
        if (_freqWidth == 0) _freqWidth = digitCount;

        return Task.FromResult(hz / 1_000_000.0);
    }

    /// <summary>
    /// Sends <c>FA&lt;Hz&gt;;</c> to command VFO-A to <paramref name="frequencyMHz"/> (FR-045).
    /// The Hz integer is rounded to the nearest integer and zero-padded to the rig's native
    /// digit width (self-calibrated from the first successful <see cref="GetDialFrequencyMhzAsync"/>
    /// call on this connection).  Falls back to 11 digits until the first poll completes (D3).
    /// The method returns after the write completes — no read-back is performed.
    /// </summary>
    /// <example>
    /// 9-digit rig: <c>14.074 MHz → FA014074000;</c><br/>
    /// 11-digit rig: <c>14.074 MHz → FA00014074000;</c>
    /// </example>
    public Task SetDialFrequencyMhzAsync(
        double            frequencyMHz,
        CancellationToken cancellationToken = default)
    {
        var hz      = (long)Math.Round(frequencyMHz * 1_000_000.0);
        var width   = _freqWidth > 0 ? _freqWidth : DefaultFreqWidth;
        var command = $"FA{hz.ToString().PadLeft(width, '0')};";
        _logger?.LogDebug("Serial CAT SET: writing '{Command}'", command);
        _port.Write(command);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task SetPttAsync(bool transmitting, CancellationToken cancellationToken = default)
        => SetPttReportedAsync(transmitting, cancellationToken);

    /// <summary>True when a logger was supplied; for the test of the production construction path.</summary>
    internal bool HasLogger => _logger is not null;

    /// <summary>
    /// Keys or unkeys with this connection's own command set (FR-135). For 9 digits the key is
    /// confirmed by reading the state back; every exit from a key that is not a confirmation
    /// writes the unkey before the exception leaves. A release is written first, never refused,
    /// and its read-back never throws.
    /// </summary>
    /// <exception cref="PttRefusedException">
    /// Key only: <c>cat-ptt-unsupported</c> (no command set; nothing written) or
    /// <c>ptt-not-confirmed</c> (the radio did not confirm; the unkey has been written).
    /// </exception>
    public async Task<PttOutcome> SetPttReportedAsync(bool transmitting, CancellationToken cancellationToken = default)
        => transmitting ? Key(cancellationToken) : await UnkeyAsync().ConfigureAwait(false);

    private PttOutcome Key(CancellationToken ct)
    {
        var set = _pttSet;
        if (set == PttCommandSet.None)
            throw new PttRefusedException("cat-ptt-unsupported");

        ct.ThrowIfCancellationRequested();

        var succeeded = false;
        try
        {
            // The key write is inside the try: a write that throws part-way may still have keyed.
            if (set == PttCommandSet.ElevenDigit)
            {
                Send(ElevenKeyCommand);
                _logger?.LogInformation(
                    "Serial CAT: PTT sent, not confirmed (no read-back for this command set).");
                succeeded = true;
                return PttOutcome.SentUnconfirmed;
            }

            Send(NineKeyCommand);

            string reply;
            try
            {
                reply = ReadPttState();
            }
            catch (TimeoutException)
            {
                _logger?.LogWarning("Serial CAT: no reply to the PTT read-back — PTT not confirmed, unkeying.");
                throw new PttRefusedException("ptt-not-confirmed");
            }

            ct.ThrowIfCancellationRequested();

            if (reply is NineKeyedByCat or NineKeyedByRadio)
            {
                _logger?.LogInformation("Serial CAT: PTT confirmed ({Reply}).", reply);
                succeeded = true;
                return PttOutcome.Confirmed;
            }

            _logger?.LogWarning(
                "Serial CAT: PTT not confirmed (read-back '{Reply}'), unkeying.", reply);
            throw new PttRefusedException("ptt-not-confirmed");
        }
        finally
        {
            // K1: whatever left the try without a success (refusal, cancellation, I/O error,
            // anything), nothing else would unkey at this point.
            if (!succeeded)
                TryUnkeyAfterFailedKey(set);
        }
    }

    private void TryUnkeyAfterFailedKey(PttCommandSet set)
    {
        try
        {
            Send(set == PttCommandSet.NineDigit ? NineUnkeyCommand : ElevenUnkeyCommand);
        }
        catch (Exception ex)
        {
            // Not rethrown: the failure that brought us here is the one to report.
            _logger?.LogError(ex,
                "Serial CAT: could not write the unkey after a failed key — the radio may still be transmitting.");
        }
    }

    private async Task<PttOutcome> UnkeyAsync()
    {
        switch (_pttSet)
        {
            case PttCommandSet.ElevenDigit:
                Send(ElevenUnkeyCommand);
                return PttOutcome.SentUnconfirmed;

            case PttCommandSet.NineDigit:
                Send(NineUnkeyCommand);   // a failed write (port gone) is the only thing that throws
                return await ConfirmUnkeyAsync().ConfigureAwait(false);

            default:
                _logger?.LogDebug("Serial CAT: no PTT command set for this radio — nothing written on release.");
                return PttOutcome.NotSupported;
        }
    }

    /// <summary>
    /// Reads the state at once and then every <see cref="ReleaseReadEveryMs"/> for up to
    /// <see cref="ReleaseWindowMs"/>, until the radio says it is unkeyed: it may still be switching
    /// back to receive right after the unkey. "Keyed by the radio itself" is only waited on; the
    /// first "still keyed by CAT" or unusable read gets one more unkey. Never cancelled, and a read
    /// never makes it throw.
    /// </summary>
    private async Task<PttOutcome> ConfirmUnkeyAsync()
    {
        var started  = _time.GetTimestamp();
        var repeated = false;
        while (true)
        {
            string? reply = null;
            try
            {
                reply = ReadPttState();
            }
            catch (Exception ex)
            {
                _logger?.LogDebug("Serial CAT: the PTT release could not be read back — {Message}", ex.Message);
            }

            var elapsed = _time.GetElapsedTime(started);
            if (reply == NineUnkeyed)
            {
                _logger?.LogInformation(
                    "Serial CAT: PTT release confirmed after {ElapsedMs} ms.", (int)elapsed.TotalMilliseconds);
                return PttOutcome.Confirmed;
            }

            if (reply != NineKeyedByRadio && !repeated)
            {
                repeated = true;
                try
                {
                    Send(NineUnkeyCommand);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex,
                        "Serial CAT: could not write the second unkey — the radio may still be transmitting.");
                    return PttOutcome.StillTransmitting;
                }
            }

            if (elapsed.TotalMilliseconds >= ReleaseWindowMs)
            {
                if (reply == NineKeyedByRadio)
                {
                    _logger?.LogWarning(
                        "Serial CAT: {ElapsedMs} ms after the unkey the radio reports it is transmitting by itself (not by CAT).",
                        (int)elapsed.TotalMilliseconds);
                    return PttOutcome.TransmittingByItself;
                }

                _logger?.LogError(
                    "Serial CAT: no confirmation of the release within {ElapsedMs} ms (last read-back '{Reply}') — " +
                    "the radio may still be transmitting.", (int)elapsed.TotalMilliseconds, reply ?? "none");
                return PttOutcome.StillTransmitting;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(ReleaseReadEveryMs), _time).ConfigureAwait(false);
        }
    }

    /// <summary>Discards stale input (so an old reply cannot confirm), asks for the state, reads it.</summary>
    private string ReadPttState()
    {
        _port.DiscardInBuffer();
        _port.Write(NineReadCommand);
        return ReadReply("TX;");
    }

    private void Send(string command)
    {
        _logger?.LogDebug("Serial CAT PTT: writing '{Command}'", command);
        _port.Write(command);
    }

    /// <summary>
    /// Reads the next reply up to <c>;</c> that says something: an empty reply or a lone <c>?</c>
    /// is skipped, within one <see cref="ReadTimeoutMs"/> deadline for the whole read. Every flavour
    /// of read timeout becomes <see cref="TimeoutException"/>.
    /// </summary>
    private string ReadReply(string query)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                var reply = _port.ReadTo(ResponseDelim);
                if (reply is not ("" or "?")) return reply;

                _logger?.LogDebug("Serial CAT: skipping reply '{Reply}' to {Query}", reply, query);
                var left = ReadTimeoutMs - (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                if (left <= 0) throw new TimeoutException();
                _port.ReadTimeout = left;
            }
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Serial CAT: no response to {query} within {ReadTimeoutMs} ms.");
        }
        catch (System.IO.IOException ex) when (
            ex.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase))
        {
            // Some OS/driver combinations surface the read timeout as an IOException.
            throw new TimeoutException($"Serial CAT: no response to {query} within {ReadTimeoutMs} ms.", ex);
        }
        finally
        {
            _port.ReadTimeout = ReadTimeoutMs;
        }
    }

    private static bool TryParseFrequency(string raw, out long hz, out int digitCount)
    {
        hz         = 0;
        digitCount = raw.Length - 2; // strip the "FA" prefix; the ";" was consumed by ReadTo
        return raw.StartsWith("FA", StringComparison.Ordinal)
            && digitCount is >= MinFreqDigits and <= MaxFreqDigits
            && long.TryParse(raw.AsSpan(2), System.Globalization.NumberStyles.None,
                             System.Globalization.CultureInfo.InvariantCulture, out hz);
    }

    /// <summary>Closes the serial port.</summary>
    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (_port.IsOpen)
            _port.Close();
        return Task.CompletedTask;
    }

    // ── IDisposable ───────────────────────────────────────────────────────────

    /// <summary>Closes and disposes the underlying serial port.</summary>
    public void Dispose()
    {
        if (_port.IsOpen)
        {
            try { _port.Close(); } catch { /* best-effort */ }
        }
        _port.Dispose();
    }
}
