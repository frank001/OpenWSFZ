using System.Buffers.Binary;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// Integration tests for <see cref="ExternalReportingService"/> (gridtracker-udp-reporting,
/// tasks 3.7 and 4.6). Uses real loopback <see cref="UdpClient"/>s — both as fake targets
/// (outbound assertions) and as synthetic inbound senders — per
/// <c>specs/external-reporting/spec.md</c>'s scenarios.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ExternalReportingServiceTests
{
    private sealed class MutableConfigStore : IConfigStore
    {
        private AppConfig _current;
        public MutableConfigStore(AppConfig initial) => _current = initial;
        public AppConfig Current => _current;
        public event Action<AppConfig>? OnSaved;
        public Task SaveAsync(AppConfig config, CancellationToken ct = default)
        {
            _current = config;
            OnSaved?.Invoke(config);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Fully-controllable <see cref="ICallsignRegionStore"/> test double for the absolute-
    /// exclusion (Tier 2) tests — an unmapped callsign resolves to <c>null</c> ("unknown region"),
    /// matching <see cref="CallsignRegionStore"/>'s own lookup-miss contract.
    /// </summary>
    private sealed class FakeCallsignRegionStore : ICallsignRegionStore
    {
        private readonly Dictionary<string, RegionInfo?> _map = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<CallsignRegionEntry> Entries => [];
        public bool IsSeedData => false;
        public void Set(string callsign, RegionInfo? region) => _map[callsign] = region;
        public RegionInfo? TryGetRegion(string callsignToken)
            => _map.TryGetValue(callsignToken, out var region) ? region : null;
        public CallsignRegionMatch? TryMatchPrefix(string callsignToken)
            => TryGetRegion(callsignToken) is { } region ? new CallsignRegionMatch(region, 0) : null;
        public Task SaveAsync(IReadOnlyList<CallsignRegionEntry> entries, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    /// <summary>
    /// Probes for a free UDP port by binding, reading the assigned port back, and releasing it —
    /// only safe to use where the returned number is never re-bound by a listener in this process
    /// (a real, observed CI flake: releasing then re-binding by number races anything else on the
    /// box that might claim the same just-freed ephemeral port in between). Test methods that need
    /// to actually receive on the port must NOT use this — bind directly to port 0 and read
    /// <c>LocalEndPoint</c> off that same live socket instead (see e.g. <c>StopAsync_SendsCloseDatagram</c>),
    /// so there is no release-then-rebind gap at all. The remaining <c>GetFreeUdpPort()</c> call
    /// sites below hand the number to the SUT as a target/config port with no test-side bind of
    /// their own (or only race a fake peer on purpose, as the #251 tests do).
    /// </summary>
    private static int GetFreeUdpPort()
    {
        using var probe = new UdpClient(0, AddressFamily.InterNetwork);
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    private static IServiceProvider BuildServiceProvider(
        IQsoController? qso = null, IExternalReplyTarget? reply = null)
    {
        var services = new ServiceCollection();
        if (qso   is not null) services.AddSingleton(qso);
        if (reply is not null) services.AddSingleton(reply);
        return services.BuildServiceProvider();
    }

    private static ExternalReportingService CreateSut(
        IConfigStore configStore, ChannelReader<DecodeBatch> channelReader,
        IServiceProvider? serviceProvider = null,
        ICallsignRegionStore? regionStore = null,
        TimeSpan? heartbeatInterval = null, TimeSpan? statusPollInterval = null,
        HttpClient? relayHttpClient = null,
        ILogger<ExternalReportingService>? logger = null)
        => new(
            channelReader,
            configStore,
            serviceProvider ?? BuildServiceProvider(),
            logger ?? NullLogger<ExternalReportingService>.Instance,
            catState: null,
            regionStore: regionStore,
            heartbeatInterval:  heartbeatInterval  ?? TimeSpan.FromSeconds(30),
            statusPollInterval: statusPollInterval ?? TimeSpan.FromMilliseconds(50),
            relayHttpClient: relayHttpClient);

    /// <summary>
    /// Fake <see cref="HttpMessageHandler"/> that records every request's URI/body and answers via
    /// a caller-supplied factory (default: <c>200 OK</c>) — used for both the follower→leader relay
    /// POST and the leader→follower Halt-Tx broadcast (<c>external-reporting-single-connection</c>),
    /// since both go through <see cref="ExternalReportingService"/>'s single shared
    /// <c>_relayHttpClient</c>. Mirrors <c>HttpCountryFileSourceTests.FakeHandler</c>'s style.
    /// </summary>
    private sealed class RecordingHttpHandler : HttpMessageHandler
    {
        public sealed record RecordedRequest(string Uri, string Body);

        private readonly List<RecordedRequest> _requests = [];
        public IReadOnlyList<RecordedRequest> Requests { get { lock (_requests) return [.. _requests]; } }

        /// <summary>Invoked per request; return <c>null</c> to answer 200 OK (the default).</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?>? ResponseFactory { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (_requests) _requests.Add(new RecordedRequest(request.RequestUri!.ToString(), body));
            return ResponseFactory?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>Captures every log entry, for assertions the DisplayName-only pattern can't cover.</summary>
    private sealed class CapturingLogger : ILogger<ExternalReportingService>
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];
        public IReadOnlyList<(LogLevel Level, string Message)> Entries { get { lock (_entries) return [.. _entries]; } }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries) _entries.Add((logLevel, formatter(state, exception)));
        }

        public bool HasEntryContaining(LogLevel level, string substring) =>
            Entries.Any(e => e.Level == level &&
                              e.Message.Contains(substring, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Receives up to <paramref name="maxDatagrams"/> datagrams within the timeout, or fewer if it elapses.</summary>
    private static async Task<List<byte[]>> ReceiveAllAsync(
        UdpClient listener, int maxDatagrams, TimeSpan timeout)
    {
        var received = new List<byte[]>();
        var deadline = DateTime.UtcNow + timeout;
        while (received.Count < maxDatagrams && DateTime.UtcNow < deadline)
        {
            using var cts = new CancellationTokenSource(deadline - DateTime.UtcNow);
            try
            {
                var result = await listener.ReceiveAsync(cts.Token).ConfigureAwait(false);
                received.Add(result.Buffer);
            }
            catch (OperationCanceledException) { break; }
        }
        return received;
    }

    private static WsjtxDatagram.MessageType ReadMessageType(byte[] datagram)
        => (WsjtxDatagram.MessageType)BinaryPrimitives.ReadUInt32BigEndian(datagram.AsSpan(8, 4));

    /// <summary>
    /// Reads the WSJT-X-protocol "Id" field — the length-prefixed UTF-8 string immediately
    /// following the magic(4)/schema(4)/type(4) header (offset 12) — out of a raw outbound
    /// datagram. Used by <c>InstanceId</c>-configurability regression tests
    /// (fix-external-reporting-appid-collision) to confirm the daemon sends the operator-
    /// configured value rather than a hardcoded literal.
    /// </summary>
    private static string ReadId(byte[] datagram)
    {
        var len = BinaryPrimitives.ReadUInt32BigEndian(datagram.AsSpan(12, 4));
        return System.Text.Encoding.UTF8.GetString(datagram.AsSpan(16, (int)len));
    }

    /// <summary>
    /// Reads the WSJT-X-protocol "Message" field out of a raw Decode datagram — the second of two
    /// length-prefixed UTF-8 strings that follow the fixed-size decode fields (New: bool,
    /// TimeMsSinceMidnightUtc: uint32, SnrDb: int32, DeltaTimeSeconds: double,
    /// DeltaFrequencyHz: uint32, then the Mode string), per
    /// <see cref="WsjtxDatagram.EncodeDecode"/>'s own field order (`WsjtxDatagram.cs:173`-187).
    /// Used to assert on decoded message content rather than a relay body's raw base64 bytes
    /// (FR-064 leak-guard, dev-task §3 — `r.Body.Contains("Q1UNK")` can never fire since the
    /// datagram bytes are base64-encoded before they ever reach the body).
    /// </summary>
    private static string ReadDecodeMessage(byte[] datagram)
    {
        var idLen = BinaryPrimitives.ReadUInt32BigEndian(datagram.AsSpan(12, 4));
        var offset = 16 + (int)idLen;
        offset += 1; // New (bool)
        offset += 4; // TimeMsSinceMidnightUtc (uint32)
        offset += 4; // SnrDb (int32)
        offset += 8; // DeltaTimeSeconds (double)
        offset += 4; // DeltaFrequencyHz (uint32)
        var modeLen = BinaryPrimitives.ReadUInt32BigEndian(datagram.AsSpan(offset, 4));
        offset += 4 + (int)modeLen; // skip Mode string
        var messageLen = BinaryPrimitives.ReadUInt32BigEndian(datagram.AsSpan(offset, 4));
        offset += 4;
        return System.Text.Encoding.UTF8.GetString(datagram.AsSpan(offset, (int)messageLen));
    }

    // ── Outbound: two simultaneous targets (task 3.7) ───────────────────────

    [Fact(DisplayName = "FR-053: Two enabled targets both receive a Decode datagram")]
    public async Task TwoEnabledTargets_BothReceiveDecode()
    {
        using var listener1 = new UdpClient(0, AddressFamily.InterNetwork);
        var port1 = ((IPEndPoint)listener1.Client.LocalEndPoint!).Port;
        using var listener2 = new UdpClient(0, AddressFamily.InterNetwork);
        var port2 = ((IPEndPoint)listener2.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets:
                [
                    new ExternalReportingTarget("A", "127.0.0.1", port1, true),
                    new ExternalReportingTarget("B", "127.0.0.1", port2, true),
                ])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            // Region set to a resolvable, non-synthetic entry — this test is about delivery
            // mechanics (two targets), not the absolute exclusion filter; an unset (null) Region
            // would now be unconditionally suppressed as "unknown region" (see the dedicated
            // exclusion tests below) and never reach either target.
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            // The timer loop also fires an immediate Heartbeat+Status burst on start (heartbeat
            // interval is 30 s in CreateSut, but the FIRST tick always fires since
            // _lastHeartbeatSentUtc starts at DateTimeOffset.MinValue) — capture enough
            // datagrams to see past that burst to the Decode datagram (no Clear is sent per cycle;
            // see fix-external-reporting-clear-and-reply-filter). margin: 3 = Heartbeat + Status +
            // Decode, the current maximum for this path — bump this if DecodeLoopAsync ever sends
            // one more datagram type ahead of Decode (see tools/check_udp_capture_margin.py).
            var recv1 = await ReceiveAllAsync(listener1, 3, TimeSpan.FromSeconds(3));
            var recv2 = await ReceiveAllAsync(listener2, 3, TimeSpan.FromSeconds(3));

            recv1.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Decode);
            recv2.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Decode);
            recv1.Should().Contain(d => Encoding_UTF8_Contains(d, "Q1TST"));
            recv2.Should().Contain(d => Encoding_UTF8_Contains(d, "Q1TST"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    private static bool Encoding_UTF8_Contains(byte[] datagram, string needle)
        => System.Text.Encoding.UTF8.GetString(datagram).Contains(needle);

    [Fact(DisplayName =
        "fix-external-reporting-appid-collision: outbound Heartbeat/Status/Decode datagrams carry " +
        "the configured InstanceId, not a hardcoded \"OpenWSFZ\" literal")]
    public async Task ConfiguredInstanceId_IsUsedInOutboundDatagrams()
    {
        // Two simultaneous instances (this change's real-world trigger: split-antenna dual-band
        // capture, 2026-07-28) would each set a distinct InstanceId; this test only needs one
        // instance configured with a non-default value to prove the field is actually read from
        // config rather than the old `private const string AppId = "OpenWSFZ"`.
        const string configuredId = "OpenWSFZ-20m";

        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled:    true,
                targets:    [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                instanceId: configuredId)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            // Heartbeat + Status (immediate first-tick burst) + Decode — same margin rationale as
            // TwoEnabledTargets_BothReceiveDecode above.
            var received = await ReceiveAllAsync(listener, 3, TimeSpan.FromSeconds(3));

            received.Select(ReadMessageType).Should().Contain(
                [WsjtxDatagram.MessageType.Heartbeat, WsjtxDatagram.MessageType.Status,
                 WsjtxDatagram.MessageType.Decode],
                "the burst must include all three message types this test asserts the Id field on");
            received.Select(ReadId).Should().AllSatisfy(id => id.Should().Be(configuredId,
                "every outbound datagram must carry the operator-configured InstanceId, not a " +
                "hardcoded literal identical across every running instance (the collision this " +
                "change fixes: two instances broadcasting the same Id are indistinguishable to " +
                "companion programs such as GridTracker)"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "FR-053: Disabled target never receives a datagram")]
    public async Task DisabledTarget_NeverReceives()
    {
        using var enabledListener  = new UdpClient(0, AddressFamily.InterNetwork);
        var enabledPort = ((IPEndPoint)enabledListener.Client.LocalEndPoint!).Port;
        using var disabledListener = new UdpClient(0, AddressFamily.InterNetwork);
        var disabledPort = ((IPEndPoint)disabledListener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets:
                [
                    new ExternalReportingTarget("Enabled",  "127.0.0.1", enabledPort,  true),
                    new ExternalReportingTarget("Disabled", "127.0.0.1", disabledPort, false),
                ])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22")]));

            var enabledRecv  = await ReceiveAllAsync(enabledListener, 2, TimeSpan.FromSeconds(3));
            var disabledRecv = await ReceiveAllAsync(disabledListener, 1, TimeSpan.FromMilliseconds(500));

            enabledRecv.Should().NotBeEmpty();
            disabledRecv.Should().BeEmpty("a disabled target must receive no datagram of any type");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── D-014: inbound bind coexists with a peer already on the target port ─

    /// <summary>
    /// Binds a "fake peer" <see cref="UdpClient"/> to <paramref name="port"/> with
    /// <c>ReuseAddress</c> set — mirroring the real WSJT-X-protocol reference behaviour (Qt's
    /// <c>ShareAddress | ReuseAddressHint</c> bind option, which every WSJT-X-protocol client
    /// including GridTracker2 uses) so this test double is a faithful stand-in for "GridTracker2
    /// is already running and bound to this port before OpenWSFZ starts" — the realistic
    /// real-world startup order D-014 was found against.
    /// </summary>
    private static UdpClient CreateFakePeer(int port)
    {
        var client = new UdpClient(AddressFamily.InterNetwork);
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        client.Client.Bind(new IPEndPoint(IPAddress.Any, port));
        return client;
    }

    /// <summary>
    /// Reads the private <c>_inboundClient</c> field via reflection: the daemon's single
    /// OS-assigned client socket (#251), whose local port is the endpoint a peer replies to.
    /// </summary>
    private static UdpClient? GetInboundClient(ExternalReportingService sut)
    {
        var field = typeof(ExternalReportingService).GetField(
            "_inboundClient", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return (UdpClient?)field!.GetValue(sut);
    }

    /// <summary>
    /// Reads the private <c>_lastDecodeBatch</c> field via reflection (external-reporting-single-
    /// connection) so a test can poll for "the background decode loop has processed this batch"
    /// instead of a fixed delay, mirroring <see cref="GetInboundClient"/> above.
    /// </summary>
    private static DecodeBatch? GetLastDecodeBatch(ExternalReportingService sut)
    {
        var field = typeof(ExternalReportingService).GetField(
            "_lastDecodeBatch", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return (DecodeBatch?)field!.GetValue(sut);
    }

    /// <summary>
    /// Reads the private <c>_followerDegraded</c> field via reflection (external-reporting-single-
    /// connection, Decision 4) so a test can observe the degrade/reconcile state transition
    /// directly rather than inferring it from UDP packet counts, which is fragile in the presence
    /// of the independent first-tick Heartbeat burst.
    /// </summary>
    private static bool GetFollowerDegraded(ExternalReportingService sut)
    {
        var field = typeof(ExternalReportingService).GetField(
            "_followerDegraded", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return (bool)field!.GetValue(sut)!;
    }

    /// <summary>
    /// Polls until <c>Reconcile</c> has opened the client socket, replacing the fixed
    /// "let Reconcile attempt the bind" delays that used to precede sending an inbound datagram
    /// (fix-flaky-test-delay-synchronization). The datagram needs the socket's endpoint to be
    /// addressed at all; the open <c>_inboundClient</c> is the real, observable barrier.
    /// </summary>
    private static Task WaitForInboundBoundAsync(ExternalReportingService sut)
        => Poll.UntilAsync(() => GetInboundClient(sut) is not null, timeout: TimeSpan.FromSeconds(5),
            timeoutMessage: () => "inbound UDP socket was never bound by Reconcile");

    // ── #251: one OS-assigned client socket; the peer holds the well-known port ──
    //
    // WSJT-X protocol model: the SERVER (GridTracker2, JTAlert, ...) owns the well-known port; the
    // CLIENT (this daemon, like WSJT-X) sends from an OS-assigned port and receives replies on that
    // same socket. These tests replace the two D-014 tests, which asserted the opposite mechanism
    // (the daemon bound the target's own port and sent from it). Real loopback UDP, no socket mocks;
    // every wait is a Poll.* positive condition (TESTING_STRATEGY section 11).

    /// <summary>The daemon's own socket, as a peer sees it: where a reply must be sent.</summary>
    private static IPEndPoint GetInboundEndpoint(ExternalReportingService sut)
        => new(IPAddress.Loopback, ((IPEndPoint)GetInboundClient(sut)!.Client.LocalEndPoint!).Port);

    private static DecodeBatch SampleBatch() => new(DateTimeOffset.UtcNow,
        [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
            Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]);

    private static AppConfig PrimaryConfig(int port, bool honourInboundCommands = false)
        => new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("GridTracker2", "127.0.0.1", port, true)],
                honourInboundCommands: honourInboundCommands)
        };

    /// <summary>
    /// Polls <paramref name="peer"/> until every type in <paramref name="wanted"/> has been seen,
    /// feeding a decode batch into <paramref name="feed"/> on each tick (a peer that binds late
    /// misses the start-up burst, so the Decode has to be re-offered). Returns the source endpoint
    /// of the last datagram — the daemon's socket, as the peer sees it.
    /// </summary>
    private static async Task<IPEndPoint> WaitForTypesAsync(
        UdpClient peer, ChannelWriter<DecodeBatch>? feed, params WsjtxDatagram.MessageType[] wanted)
    {
        var seen = new HashSet<WsjtxDatagram.MessageType>();
        IPEndPoint? source = null;
        await Poll.UntilAsync(() =>
        {
            feed?.TryWrite(SampleBatch());
            while (peer.Available > 0)
            {
                IPEndPoint? from = null;
                var buf = peer.Receive(ref from);
                seen.Add(ReadMessageType(buf));
                source = from;
            }
            return wanted.All(seen.Contains);
        }, timeout: TimeSpan.FromSeconds(10),
           timeoutMessage: () => $"peer never saw {string.Join("+", wanted)}; saw {string.Join(",", seen)}");
        return source!;
    }

    private static readonly TimeSpan FastHeartbeat = TimeSpan.FromMilliseconds(100);

    [Fact(DisplayName = "#251 T1: daemon started first, a peer binding the target port afterwards receives Status and Decode")]
    public async Task EphemeralSocket_DaemonFirst_PeerReceives()
    {
        var port    = GetFreeUdpPort();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(PrimaryConfig(port)), channel.Reader,
                              heartbeatInterval: FastHeartbeat);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            using var peer = CreateFakePeer(port);
            await WaitForTypesAsync(peer, channel.Writer,
                WsjtxDatagram.MessageType.Status, WsjtxDatagram.MessageType.Decode);
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "#251 T2: peer bound first, then the daemon starts: the peer receives Status and Decode")]
    public async Task EphemeralSocket_PeerFirst_PeerReceives()
    {
        var port    = GetFreeUdpPort();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(PrimaryConfig(port)), channel.Reader,
                              heartbeatInterval: FastHeartbeat);

        using var peer = CreateFakePeer(port);
        using var cts  = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForTypesAsync(peer, channel.Writer,
                WsjtxDatagram.MessageType.Status, WsjtxDatagram.MessageType.Decode);
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "#251 T3: the peer socket is replaced while the daemon runs: the new peer receives")]
    public async Task EphemeralSocket_PeerRestart_NewPeerReceives()
    {
        var port    = GetFreeUdpPort();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(PrimaryConfig(port)), channel.Reader,
                              heartbeatInterval: FastHeartbeat);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var first = CreateFakePeer(port);
            try
            {
                await WaitForTypesAsync(first, channel.Writer,
                    WsjtxDatagram.MessageType.Status, WsjtxDatagram.MessageType.Decode);
            }
            finally { first.Dispose(); }

            using var second = CreateFakePeer(port);
            await WaitForTypesAsync(second, channel.Writer,
                WsjtxDatagram.MessageType.Status, WsjtxDatagram.MessageType.Decode);
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "#251 T4: Halt Tx and Reply sent to the datagram's source endpoint reach the daemon")]
    public async Task EphemeralSocket_RepliesToSourceEndpoint_ReachDaemon()
    {
        var port  = GetFreeUdpPort();
        var qso   = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var reply = Substitute.For<IExternalReplyTarget>();
        reply.TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(PrimaryConfig(port, honourInboundCommands: true)),
                              channel.Reader, BuildServiceProvider(qso: qso, reply: reply),
                              heartbeatInterval: FastHeartbeat);

        using var peer = CreateFakePeer(port);
        using var cts  = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            // The peer answers to wherever the datagram came from, as GridTracker2 / JTAlert do.
            var source = await WaitForTypesAsync(peer, null, WsjtxDatagram.MessageType.Heartbeat);

            var haltTx = BuildHaltTxDatagram();
            await peer.SendAsync(haltTx, haltTx.Length, source);
            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));

            var replyDatagram = BuildReplyDatagram("CQ Q1TST JO22");
            await peer.SendAsync(replyDatagram, replyDatagram.Length, source);
            await Poll.WaitForCallAsync(() => reply.ReceivedCalls(),
                nameof(IExternalReplyTarget.TryEngageAsync), timeout: TimeSpan.FromSeconds(5));
            await reply.Received(1).TryEngageAsync("Q1TST", Arg.Any<CancellationToken>());
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "#251 T5: the target port stays free while the daemon runs (a bind of it succeeds)")]
    public async Task EphemeralSocket_TargetPortStaysFree()
    {
        var port    = GetFreeUdpPort();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(PrimaryConfig(port)), channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            // Asserts only that the bind succeeds: ExclusiveAddressUse semantics differ per OS.
            var act = () => { using var probe = new UdpClient(new IPEndPoint(IPAddress.Any, port)); };
            act.Should().NotThrow("the daemon must not hold the primary target's port (#251)");
            ((IPEndPoint)GetInboundClient(sut)!.Client.LocalEndPoint!).Port.Should().NotBe(port);
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    /// <remarks>
    /// Windows only (xunit 2.9.3 has no runtime skip, so it returns early elsewhere, the repo's
    /// existing convention): <c>SIO_UDP_CONNRESET</c> is a Windows behaviour. Without the
    /// IOControl call, an ICMP port-unreachable from sending to a closed port surfaces as a
    /// <see cref="SocketException"/> (10054) on the next receive and is logged as
    /// "inbound socket error". The secondary listener makes "at least 20 sends to the closed
    /// primary" a positive condition: it is sent each datagram BEFORE the primary, so N datagrams
    /// there imply at least N-1 sends to the closed port.
    /// </remarks>
    [Fact(DisplayName = "#251 T6: sends to an absent peer raise no inbound socket error (Windows) and Halt Tx still arrives")]
    public async Task EphemeralSocket_PeerAbsent_NoConnResetNoise()
    {
        if (!OperatingSystem.IsWindows()) return; // Windows-only behaviour; explicit early return

        const int MinSendsToClosedPort = 20;
        var closedPort = GetFreeUdpPort();   // nothing ever binds it
        using var secondary = new UdpClient(0, AddressFamily.InterNetwork);
        var secondaryPort = ((IPEndPoint)secondary.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets:
                [
                    new ExternalReportingTarget("Absent",    "127.0.0.1", closedPort,    true),
                    new ExternalReportingTarget("Secondary", "127.0.0.1", secondaryPort, true),
                ])
        };
        // The primary is index 0; the secondary's client is added to the send list first (see
        // SendToAllEnabledAsync), so it sees each datagram before the primary does.
        var qso = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var logger  = new CapturingLogger();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(config), channel.Reader,
                              BuildServiceProvider(qso: qso),
                              heartbeatInterval: TimeSpan.FromMilliseconds(10), logger: logger);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var count = 0;
            await Poll.UntilAsync(() =>
            {
                while (secondary.Available > 0)
                {
                    IPEndPoint? from = null;
                    secondary.Receive(ref from);
                    count++;
                }
                return count >= MinSendsToClosedPort + 1;
            }, timeout: TimeSpan.FromSeconds(10),
               timeoutMessage: () => $"only {count} datagrams reached the secondary target");

            // A sender that is not the (absent) primary, addressed at the daemon's own socket.
            using var other = new UdpClient(AddressFamily.InterNetwork);
            var haltTx = BuildHaltTxDatagram();
            await other.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));
            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));

            logger.Entries.Where(e => e.Message.Contains("inbound socket error", StringComparison.OrdinalIgnoreCase))
                  .Should().BeEmpty("SIO_UDP_CONNRESET must stop ICMP port-unreachable from failing the receive loop");
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    [Fact(DisplayName = "#251 T7: the source port is stable when the primary target's port changes mid-run")]
    public async Task EphemeralSocket_TargetPortChange_KeepsSourcePort()
    {
        var port1 = GetFreeUdpPort();
        var port2 = GetFreeUdpPort();
        var store   = new MutableConfigStore(PrimaryConfig(port1));
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, heartbeatInterval: FastHeartbeat);

        using var peer1 = CreateFakePeer(port1);
        using var peer2 = CreateFakePeer(port2);
        using var cts   = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var before = await WaitForTypesAsync(peer1, null, WsjtxDatagram.MessageType.Heartbeat);

            await store.SaveAsync(PrimaryConfig(port2), CancellationToken.None);

            var after = await WaitForTypesAsync(peer2, null, WsjtxDatagram.MessageType.Heartbeat);
            after.Port.Should().Be(before.Port,
                "a change of the primary's port must not recreate the socket (stable source port)");
        }
        finally { await sut.StopAsync(CancellationToken.None); }
    }

    // ── Absolute exclusion of synthetic/unknown-region traffic (no exceptions) ──
    //
    // dev-tasks/2026-07-12-gridtracker-udp-reporting-review-fixes.md §4. Every test in this
    // section runs with DecodeNoiseSuppressionConfig.SuppressUnknownRegion=false AND
    // SuppressSynthetic=false — the exact condition that lets unknown/synthetic decodes reach
    // this service's inbound channel today — to prove the exclusion inside
    // ExternalReportingService itself is unconditional and does not depend on that operator
    // setting remaining on.

    [Fact(DisplayName = "AC-3: unknown-region and synthetic decodes are never sent, even with suppression off")]
    public async Task Decode_UnknownRegionAndSynthetic_NeverSentEvenWithSuppressionOff()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
            DecodeNoiseSuppression = new DecodeNoiseSuppressionConfig
            {
                SuppressUnknownRegion = false,
                SuppressSynthetic     = false,
            },
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
            [
                new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1NORM JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false)),
                new DecodeResult(Time: "12:00:00", Snr: -6, Dt: 0.1, FreqHz: 1600, Message: "CQ Q9UNK JO22",
                    Region: null),
                new DecodeResult(Time: "12:00:00", Snr: -7, Dt: 0.1, FreqHz: 1700, Message: "CQ Q1SYN JO22",
                    Region: new RegionInfo(Continent: null, Entity: "Synthetic (R&R Study)", Synthetic: true)),
            ]));

            var recv = await ReceiveAllAsync(listener, 4, TimeSpan.FromSeconds(3));

            var decodeDatagrams = recv.Where(d => ReadMessageType(d) == WsjtxDatagram.MessageType.Decode).ToList();
            decodeDatagrams.Should().HaveCount(1, "only the normal (resolvable, non-synthetic) decode may be sent");
            Encoding_UTF8_Contains(decodeDatagrams[0], "Q1NORM").Should().BeTrue();
            recv.Should().NotContain(d => Encoding_UTF8_Contains(d, "Q9UNK"));
            recv.Should().NotContain(d => Encoding_UTF8_Contains(d, "Q1SYN"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "fix-external-reporting-clear-and-reply-filter: no Clear is ever sent from the decode loop")]
    public async Task Decode_AllResultsSuppressed_NeverSendsClear()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
            DecodeNoiseSuppression = new DecodeNoiseSuppressionConfig
            {
                SuppressUnknownRegion = false,
                SuppressSynthetic     = false,
            },
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
            [
                new DecodeResult(Time: "12:00:00", Snr: -6, Dt: 0.1, FreqHz: 1600, Message: "CQ Q9UNK JO22", Region: null),
                new DecodeResult(Time: "12:00:00", Snr: -7, Dt: 0.1, FreqHz: 1700, Message: "CQ Q1SYN JO22",
                    Region: new RegionInfo(Continent: null, Entity: "Synthetic (R&R Study)", Synthetic: true)),
            ]));

            // No Clear datagram is ever sent from the decode loop (fix-external-reporting-clear-
            // and-reply-filter) — only the initial Heartbeat+Status burst is expected here, so a
            // short timeout requesting more datagrams than will ever arrive is deliberate: it
            // proves absence rather than timing out waiting for a message that will never come.
            var recv = await ReceiveAllAsync(listener, 3, TimeSpan.FromSeconds(1));

            recv.Should().NotContain(d => ReadMessageType(d) == WsjtxDatagram.MessageType.Clear,
                "Clear must never be sent from the per-cycle decode loop, regardless of how many " +
                "decodes the exclusion filter removes — real WSJT-X only sends Clear on an operator " +
                "erase action or graceful shutdown");
            recv.Should().NotContain(d => ReadMessageType(d) == WsjtxDatagram.MessageType.Decode,
                "every decode in this batch is unknown-region or synthetic — none may be sent");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "fix-external-reporting-clear-and-reply-filter: StopAsync sends Clear to every enabled target")]
    public async Task StopAsync_SendsClearToEveryEnabledTarget()
    {
        using var listener1 = new UdpClient(0, AddressFamily.InterNetwork);
        var port1 = ((IPEndPoint)listener1.Client.LocalEndPoint!).Port;
        using var listener2 = new UdpClient(0, AddressFamily.InterNetwork);
        var port2 = ((IPEndPoint)listener2.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets:
                [
                    new ExternalReportingTarget("A", "127.0.0.1", port1, true),
                    new ExternalReportingTarget("B", "127.0.0.1", port2, true),
                ])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);

        // Wait for the initial Heartbeat+Status burst to actually be sent (proving the send loop
        // initialized) before stopping, rather than a blind fixed delay. Consuming these datagrams
        // from listener1 is safe — the assertions below only require Clear+Close, and listener2's
        // own buffered burst is untouched.
        (await ReceiveAllAsync(listener1, 2, TimeSpan.FromSeconds(3)))
            .Should().NotBeEmpty("the initial Heartbeat+Status burst must be sent before stop");
        await sut.StopAsync(CancellationToken.None);

        // Capture ONE generous batch spanning any residual initial-burst datagrams and the
        // stop-time Clear/Close, and assert with Should().Contain — robust to extra noise, matching
        // every other test in this file (e.g. TwoEnabledTargets_BothReceiveDecode above). Not a
        // drain-to-an-exact-count (that was flaky: a slow/delayed leftover burst datagram could
        // arrive just after an exact-count drain "finished," then crowd Close out of the receive's
        // own exact cap). margin: 6 requested against a maximum of 4 ever sent (Heartbeat, Status,
        // Clear, Close) — 2 slots of deliberate headroom.
        var recv1 = await ReceiveAllAsync(listener1, 6, TimeSpan.FromSeconds(3));
        var recv2 = await ReceiveAllAsync(listener2, 6, TimeSpan.FromSeconds(3));

        recv1.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Clear,
            "graceful shutdown SHALL send Clear to every enabled target");
        recv1.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Close,
            "graceful shutdown SHALL send Close alongside Clear, as before");
        recv2.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Clear,
            "graceful shutdown SHALL send Clear to every enabled target");
        recv2.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Close,
            "graceful shutdown SHALL send Close alongside Clear, as before");
    }

    [Fact(DisplayName = "AC-4: Status blanks DxCall/DxGrid for a synthetic active partner")]
    public async Task Status_SyntheticPartner_DxCallAndGridBlanked()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var qso = Substitute.For<IQsoController>();
        qso.Partner.Returns("Q1SYN");
        qso.Keying.Returns(true);

        var regionStore = new FakeCallsignRegionStore();
        regionStore.Set("Q1SYN", new RegionInfo(Continent: null, Entity: "Synthetic (R&R Study)", Synthetic: true));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader,
            BuildServiceProvider(qso: qso), regionStore: regionStore,
            heartbeatInterval: TimeSpan.FromSeconds(30), statusPollInterval: TimeSpan.FromMilliseconds(50));

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var recv = await ReceiveAllAsync(listener, 2, TimeSpan.FromSeconds(3));

            var statusDatagrams = recv.Where(d => ReadMessageType(d) == WsjtxDatagram.MessageType.Status).ToList();
            statusDatagrams.Should().NotBeEmpty();
            statusDatagrams.Should().NotContain(d => Encoding_UTF8_Contains(d, "Q1SYN"),
                "DxCall must never name a synthetic partner, even while an active QSO with it is in progress");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "AC-4 regression: Status still populates DxCall for a normal, resolvable partner")]
    public async Task Status_NormalPartner_DxCallPopulated()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var qso = Substitute.For<IQsoController>();
        qso.Partner.Returns("Q1NORM");
        qso.Keying.Returns(false);

        var regionStore = new FakeCallsignRegionStore();
        regionStore.Set("Q1NORM", new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader,
            BuildServiceProvider(qso: qso), regionStore: regionStore,
            heartbeatInterval: TimeSpan.FromSeconds(30), statusPollInterval: TimeSpan.FromMilliseconds(50));

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var recv = await ReceiveAllAsync(listener, 2, TimeSpan.FromSeconds(3));

            var statusDatagrams = recv.Where(d => ReadMessageType(d) == WsjtxDatagram.MessageType.Status).ToList();
            statusDatagrams.Should().Contain(d => Encoding_UTF8_Contains(d, "Q1NORM"),
                "a real, resolvable partner callsign must still appear in DxCall as before");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "AC-4: NotifyQsoLogged never sends for a synthetic or unknown-region partner")]
    public async Task NotifyQsoLogged_SyntheticOrUnknownPartner_NeverSent()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var regionStore = new FakeCallsignRegionStore();
        regionStore.Set("Q1SYN", new RegionInfo(Continent: null, Entity: "Synthetic (R&R Study)", Synthetic: true));
        // "Q9UNK" left unmapped — resolves to null ("unknown region"), matching a lookup miss.

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, regionStore: regionStore);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            QsoRecord MakeRecord(string partner) => new()
            {
                PartnerCallsign  = partner,
                PartnerGrid      = "JO22",
                RstSent          = "+05",
                RstRcvd          = "-03",
                QsoStartUtc      = new DateTime(2026, 7, 12, 14, 29, 15, DateTimeKind.Utc),
                QsoEndUtc        = new DateTime(2026, 7, 12, 14, 30, 0, DateTimeKind.Utc),
                OperatorCallsign = "Q1OFZ",
                OperatorGrid     = "JO33",
                DialFrequencyMHz = 14.074,
            };

            sut.NotifyQsoLogged(MakeRecord("Q1SYN"));
            sut.NotifyQsoLogged(MakeRecord("Q9UNK"));

            // Give both sends a chance to arrive if they were (incorrectly) not suppressed.
            var recv = await ReceiveAllAsync(listener, 4, TimeSpan.FromMilliseconds(800));

            recv.Should().NotContain(d => ReadMessageType(d) == WsjtxDatagram.MessageType.QsoLogged,
                "no QSOLogged datagram may ever be sent for a synthetic or unknown-region partner");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "AC-4 regression: NotifyQsoLogged still sends for a normal, resolvable partner")]
    public async Task NotifyQsoLogged_NormalPartner_StillSent()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var regionStore = new FakeCallsignRegionStore();
        regionStore.Set("Q1NORM", new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)]),
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, regionStore: regionStore);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            sut.NotifyQsoLogged(new QsoRecord
            {
                PartnerCallsign  = "Q1NORM",
                PartnerGrid      = "JO22",
                RstSent          = "+05",
                RstRcvd          = "-03",
                QsoStartUtc      = new DateTime(2026, 7, 12, 14, 29, 15, DateTimeKind.Utc),
                QsoEndUtc        = new DateTime(2026, 7, 12, 14, 30, 0, DateTimeKind.Utc),
                OperatorCallsign = "Q1OFZ",
                OperatorGrid     = "JO33",
                DialFrequencyMHz = 14.074,
            });

            // margin: 3 = Heartbeat + Status + QsoLogged, the current maximum for this path
            // (StopAsync is never called here, so no Clear/Close compete for the capture window).
            var recv = await ReceiveAllAsync(listener, 3, TimeSpan.FromSeconds(3));

            recv.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.QsoLogged);
            recv.Should().Contain(d => Encoding_UTF8_Contains(d, "Q1NORM"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── Outbound: QSOLogged (task 3.5/3.7) ──────────────────────────────────

    [Fact(DisplayName = "FR-053: NotifyQsoLogged sends a QSOLogged datagram to the enabled target")]
    public async Task NotifyQsoLogged_SendsQsoLoggedDatagram()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        // Region store resolves the partner to a non-synthetic entity — this test is about
        // delivery mechanics, not the absolute exclusion filter; an unmapped (null-resolving)
        // partner would now be unconditionally suppressed (see the dedicated exclusion tests
        // below).
        var regionStore = new FakeCallsignRegionStore();
        regionStore.Set("Q1TST", new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false));
        var sut = CreateSut(store, channel.Reader, regionStore: regionStore);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            sut.NotifyQsoLogged(new QsoRecord
            {
                PartnerCallsign  = "Q1TST",
                PartnerGrid      = "JO22",
                RstSent          = "+05",
                RstRcvd          = "-03",
                QsoStartUtc      = new DateTime(2026, 7, 12, 14, 29, 15, DateTimeKind.Utc),
                QsoEndUtc        = new DateTime(2026, 7, 12, 14, 30, 0, DateTimeKind.Utc),
                OperatorCallsign = "Q1OFZ",
                OperatorGrid     = "JO33",
                DialFrequencyMHz = 14.074,
            });

            // The timer loop also fires an immediate Heartbeat+Status burst on start — capture
            // enough datagrams to see past it to the QSOLogged datagram. margin: 3 = Heartbeat +
            // Status + QsoLogged, the current maximum for this path (no StopAsync call here).
            var recv = await ReceiveAllAsync(listener, 3, TimeSpan.FromSeconds(3));

            recv.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.QsoLogged);
            recv.Should().Contain(d => Encoding_UTF8_Contains(d, "Q1TST"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── Outbound: Close on shutdown (task 3.6) ──────────────────────────────

    [Fact(DisplayName = "FR-053: StopAsync sends a Close datagram before closing sockets")]
    public async Task StopAsync_SendsCloseDatagram()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);

        await sut.StopAsync(CancellationToken.None);

        // A Heartbeat/Status may or may not have raced ahead of the immediate StopAsync (timer
        // loop scheduling is not deterministic), and StopAsync itself now sends Clear ahead of
        // Close (fix-external-reporting-clear-and-reply-filter, task 1.2) — so up to 4 datagrams
        // (Heartbeat, Status, Clear, Close) may arrive. Capturing exactly 3 here previously
        // truncated Close off the end on a slower/differently-scheduled runner (observed on
        // ubuntu-latest CI, fixed in PR #91 by bumping to 4 — still zero headroom against that
        // same maximum, so widened again here). margin: 6 requested against a maximum of 4 —
        // matching StopAsync_SendsClearToEveryEnabledTarget's own established headroom above, so
        // one more datagram type added to StopAsync doesn't immediately re-break this test too;
        // assert Close is present, not that it's the only or the Nth datagram.
        var recv = await ReceiveAllAsync(listener, 6, TimeSpan.FromSeconds(3));
        recv.Select(ReadMessageType).Should().Contain(WsjtxDatagram.MessageType.Close);
    }

    // ── Enable/disable posture (spec: "ExternalReportingService is inert by default") ──

    [Fact(DisplayName = "Disabled config opens no outbound socket — nothing is sent")]
    public async Task Disabled_OpensNoSocket()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig(); // ExternalReporting defaults: Enabled=false
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22")]));

            var recv = await ReceiveAllAsync(listener, 1, TimeSpan.FromMilliseconds(500));
            recv.Should().BeEmpty("externalReporting.enabled=false must open no sockets and send nothing");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── Inbound: malformed datagram resilience (tasks 2.4/4.1/4.6) ──────────

    [Fact(DisplayName = "FR-054: Inbound listener discards a malformed datagram and keeps accepting well-formed ones")]
    public async Task InboundListener_DiscardsMalformed_ContinuesAccepting()
    {
        var port = GetFreeUdpPort();

        var qso = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(qso: qso));

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            // 1) Garbage — must not crash the listener.
            var garbage = new byte[] { 0x01, 0x02, 0x03 };
            await sender.SendAsync(garbage, garbage.Length, GetInboundEndpoint(sut));

            // 2) A well-formed Halt Tx afterward must still be processed. FIFO delivery on the
            // single inbound socket means it is read after the garbage above with no pacing delay;
            // the final AbortAsync barrier proves the listener survived the garbage and processed it.
            var haltTx = new byte[16];
            BinaryPrimitives.WriteUInt32BigEndian(haltTx.AsSpan(0), WsjtxDatagram.Magic);
            BinaryPrimitives.WriteUInt32BigEndian(haltTx.AsSpan(4), WsjtxDatagram.SchemaVersion);
            BinaryPrimitives.WriteUInt32BigEndian(haltTx.AsSpan(8), (uint)WsjtxDatagram.MessageType.HaltTx);
            // Id string: length=0 (empty).
            BinaryPrimitives.WriteUInt32BigEndian(haltTx.AsSpan(12), 0);
            await sender.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));
            await qso.Received(1).AbortAsync(Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── Inbound: Halt Tx always honoured regardless of honourInboundCommands ──

    [Theory(DisplayName = "FR-054: Halt Tx aborts regardless of honourInboundCommands")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HaltTx_AlwaysHonoured(bool honourInboundCommands)
    {
        var port = GetFreeUdpPort();
        var qso  = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: honourInboundCommands)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(qso: qso));

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var haltTx = BuildHaltTxDatagram();
            await sender.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));
            await qso.Received(1).AbortAsync(Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    private static byte[] BuildHaltTxDatagram()
    {
        var buf = new byte[17];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0), WsjtxDatagram.Magic);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4), WsjtxDatagram.SchemaVersion);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8), (uint)WsjtxDatagram.MessageType.HaltTx);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(12), 0); // Id: empty string
        buf[16] = 1; // AutoTxOnly = true
        return buf;
    }

    // ── Inbound: Reply gated by honourInboundCommands ───────────────────────

    [Fact(DisplayName = "FR-054: Reply is ignored when honourInboundCommands is disabled")]
    public async Task Reply_IgnoredWhenOptedOut()
    {
        var port  = GetFreeUdpPort();
        var reply = Substitute.For<IExternalReplyTarget>();
        reply.TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: false)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(reply: reply));

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var datagram = BuildReplyDatagram("CQ Q1TST JO22");
            await sender.SendAsync(datagram, datagram.Length, GetInboundEndpoint(sut));

            // Poll for the (forbidden) engage and require it never happens within the window,
            // instead of a bare fixed delay — the datagram is delivered on loopback well inside it.
            var engaged = async () => await Poll.WaitForCallAsync(() => reply.ReceivedCalls(),
                nameof(IExternalReplyTarget.TryEngageAsync), timeout: TimeSpan.FromMilliseconds(500));
            await engaged.Should().ThrowAsync<TimeoutException>();
            await reply.DidNotReceive().TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "Reply engages the named callsign when honourInboundCommands is enabled")]
    public async Task Reply_EngagesWhenOptedIn()
    {
        var port  = GetFreeUdpPort();
        var reply = Substitute.For<IExternalReplyTarget>();
        reply.TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: true)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(reply: reply));

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var datagram = BuildReplyDatagram("CQ Q1TST JO22");
            await sender.SendAsync(datagram, datagram.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => reply.ReceivedCalls(),
                nameof(IExternalReplyTarget.TryEngageAsync), timeout: TimeSpan.FromSeconds(5));
            await reply.Received(1).TryEngageAsync("Q1TST", Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// A real-layout Reply (#257; NetworkMessage.hpp Reply, In, 4; bytes captured from GridTracker2):
    /// the literal prefix (header, Id "QA-PROBE", Time, snr, delta time, delta frequency 1234,
    /// Mode "~"), then the Message, then the literal trailer (Low confidence 0, Modifiers 0).
    /// There is no "New" byte. Only the message is substituted.
    /// </summary>
    private static byte[] BuildReplyDatagram(string message)
    {
        var prefix  = Convert.FromHexString(
            "adbccbda" + "00000003" + "00000004" +              // magic, schema 3, type 4 (Reply)
            "00000008" + "51412d50524f4245" +                   // Id "QA-PROBE"
            "0385cb60" + "fffffff6" + "3fb999999999999a" +      // Time, snr -10, delta time 0.1
            "000004d2" + "00000001" + "7e");                    // delta frequency 1234, Mode "~"
        var text    = System.Text.Encoding.UTF8.GetBytes(message);
        var length  = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)text.Length);
        var trailer = Convert.FromHexString("0000");            // Low confidence 0, Modifiers 0
        return [.. prefix, .. length, .. text, .. trailer];
    }

    // ── Inbound: Free Text gated and a no-op ────────────────────────────────

    [Fact(DisplayName = "Free Text is stored when honourInboundCommands is enabled but has no transmission effect")]
    public async Task FreeText_StoredWhenOptedIn_NoTransmissionEffect()
    {
        var port = GetFreeUdpPort();
        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: true)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var buf = new List<byte>();
            void U32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); buf.AddRange(b.ToArray()); }
            void Str(string s) { var bytes = System.Text.Encoding.UTF8.GetBytes(s); U32((uint)bytes.Length); buf.AddRange(bytes); }
            U32(WsjtxDatagram.Magic);
            U32(WsjtxDatagram.SchemaVersion);
            U32((uint)WsjtxDatagram.MessageType.FreeText);
            Str("");
            Str("TEST MSG");
            buf.Add(1);
            await sender.SendAsync(buf.ToArray(), buf.Count, GetInboundEndpoint(sut));

            await Poll.WaitForEqualAsync(() => sut.LastFreeText, "TEST MSG",
                timeout: TimeSpan.FromSeconds(5));
            sut.LastFreeText.Should().Be("TEST MSG");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── Inbound: Close is logged only, never terminates the daemon ─────────

    [Fact(DisplayName = "FR-054: Inbound Close is logged only and the listener keeps running afterward")]
    public async Task InboundClose_DoesNotStopListener()
    {
        var port = GetFreeUdpPort();
        var qso  = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(qso: qso));

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var closeDatagram = WsjtxDatagram.EncodeClose("GridTracker2");
            await sender.SendAsync(closeDatagram, closeDatagram.Length, GetInboundEndpoint(sut));

            // The listener must still be alive: a subsequent Halt Tx is still processed. FIFO
            // delivery means the Halt Tx below is read after this Close with no pacing delay.
            var haltTx = BuildHaltTxDatagram();
            await sender.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));
            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));

            await qso.Received(1).AbortAsync(Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    // external-reporting-single-connection
    // ═══════════════════════════════════════════════════════════════════════

    private static readonly JsonSerializerOptions RelayJsonOptions =
        new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // ── 2.5: Follower-side relay send path ──────────────────────────────────

    [Fact(DisplayName =
        "FR-064: Follower relays one decode cycle's Status+Decode as a single ordered POST")]
    public async Task Follower_RelaysStatusThenDecode_AsOneOrderedBatch()
    {
        var handler    = new RecordingHttpHandler();
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled:    true,
                role:       "follower",
                leaderUrl:  "http://127.0.0.1:9999",
                targets:    [],
                instanceId: "OpenWSFZ-Follower")
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, relayHttpClient: httpClient);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            await Poll.UntilAsync(
                () => handler.Requests.Any(r => r.Body.Contains("\"type\":\"Decode\"")),
                timeout: TimeSpan.FromSeconds(5));

            var req  = handler.Requests.First(r => r.Body.Contains("\"type\":\"Decode\""));
            req.Uri.Should().Be("http://127.0.0.1:9999/api/v1/external-reporting/relay");

            var body = JsonSerializer.Deserialize<RelayBatchRequest>(req.Body, RelayJsonOptions)!;
            body.FollowerInstanceId.Should().Be("OpenWSFZ-Follower");

            var statusIdx = body.Datagrams.FindIndex(d => d.Type == "Status");
            var decodeIdx = body.Datagrams.FindIndex(d => d.Type == "Decode");
            statusIdx.Should().BeGreaterThanOrEqualTo(0, "the first cycle's Status is always changed/due");
            decodeIdx.Should().BeGreaterThan(statusIdx,
                "Status must immediately precede Decode within the same relay batch (design.md Decision 3)");

            var decodeBytes = Convert.FromBase64String(body.Datagrams[decodeIdx].BytesBase64);
            ReadMessageType(decodeBytes).Should().Be(WsjtxDatagram.MessageType.Decode);
            ReadId(decodeBytes).Should().Be("OpenWSFZ-Follower");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName =
        "FR-064: Follower's absolute synthetic/unknown-region exclusion applies before a datagram " +
        "ever reaches the relay path")]
    public async Task Follower_AbsoluteExclusion_AppliesBeforeRelay()
    {
        var handler    = new RecordingHttpHandler();
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled:   true,
                role:      "follower",
                leaderUrl: "http://127.0.0.1:9999",
                targets:   [])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, relayHttpClient: httpClient,
            heartbeatInterval: TimeSpan.FromMinutes(10)); // keep Status "not due" across both batches

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            // First batch: empty results — establishes _lastStatus/_lastStatusSentUtc via the
            // Status-changed-or-due grouping check in DecodeLoopAsync, producing exactly one POST
            // (Status only, no Decode datagrams to group with it).
            //
            // The baseline below must not be a raw count: the follower's unconditional startup
            // Heartbeat (TimerLoopAsync's body runs immediately on tick 1, before the first
            // Task.Delay) and this batch's own Status POST are two independent producers racing to
            // satisfy a "Count >= 1" predicate — whichever lands first "completes" the poll while
            // the other is still in flight, so the read of countAfterFirstBatch below can catch
            // either 1 or 2 depending purely on scheduling (FR-064 flake, corrected diagnosis
            // 2026-09-01: draining one before writing the batch does not fix this, since the Status
            // POST does not exist until the batch is written). Wait for BOTH known startup
            // emissions by content instead of a count, per the :1365 idiom already in this file.
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow, []));
            await Poll.UntilAsync(
                () => handler.Requests.Any(r => r.Body.Contains("\"type\":\"Heartbeat\""))
                   && handler.Requests.Any(r => r.Body.Contains("\"type\":\"Status\"")),
                timeout: TimeSpan.FromSeconds(5));
            var countAfterFirstBatch = handler.Requests.Count;

            // Second batch: one Region:null (unknown-region) decode, same Status as before (not
            // yet due for a heartbeat-interval-forced resend) — pending is therefore empty and no
            // relay POST should be sent for this batch at all.
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:01", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1UNK JO22",
                    Region: null)]));

            // Give the decode loop a moment to process the second batch, then assert no additional
            // request appeared and none of the recorded requests ever carried "Q1UNK".
            await Task.Delay(TimeSpan.FromMilliseconds(300));
            handler.Requests.Count.Should().Be(countAfterFirstBatch,
                "a batch containing only an absolutely-excluded Decode result must produce no relay POST");

            // Was `NotContain(r => r.Body.Contains("Q1UNK"))` — structurally incapable of failing:
            // every relayed body is a RelayBatchRequest whose datagrams are base64-encoded
            // (ExternalReportingService.cs:856), so the plaintext message can never appear in
            // r.Body regardless of whether the exclusion logic works. Deserialise and inspect the
            // decoded datagrams instead, per the :1371 idiom already in this file.
            var leakedMessages = handler.Requests
                .Select(r => JsonSerializer.Deserialize<RelayBatchRequest>(r.Body, RelayJsonOptions)!)
                .SelectMany(b => b.Datagrams)
                .Where(d => d.Type == "Decode")
                .Select(d => ReadDecodeMessage(Convert.FromBase64String(d.BytesBase64)));
            leakedMessages.Should().NotContain(msg => msg.Contains("Q1UNK"));
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName =
        "FR-064: Follower degrades to direct send under its own instanceId when its leader is unreachable")]
    public async Task Follower_DegradesToDirectSend_WhenLeaderUnreachable()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var targetPort = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var handler = new RecordingHttpHandler
        {
            ResponseFactory = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        };
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled:    true,
                role:       "follower",
                leaderUrl:  "http://127.0.0.1:9999",
                targets:    [new ExternalReportingTarget("A", "127.0.0.1", targetPort, true)],
                instanceId: "OpenWSFZ-Follower")
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, relayHttpClient: httpClient);

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            var received = await ReceiveAllAsync(listener, 1, TimeSpan.FromSeconds(5));
            received.Should().ContainSingle(
                "relay failure (503 from the leader) must degrade to a direct UDP send to targets");
            ReadId(received[0]).Should().Be("OpenWSFZ-Follower",
                "the degraded direct send still carries this instance's own instanceId");

            handler.Requests.Should().NotBeEmpty("a relay attempt must still have been made first");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName =
        "FR-064: Follower automatically resumes relaying once its leader becomes reachable again")]
    public async Task Follower_ResumesRelaying_OnceLeaderReachableAgain()
    {
        // Observes the _followerDegraded state transition directly (GetFollowerDegraded) rather
        // than inferring it from UDP packet counts or HTTP body text-matching: the independent
        // first-tick Heartbeat burst (TimerLoopAsync) also relays/degrades on its own schedule
        // alongside the decode-cycle batches this test drives, and a relayed body is base64 (its
        // bytes do not contain the plaintext callsign), so counting/matching on either is fragile.
        var leaderUp = false;
        var handler = new RecordingHttpHandler
        {
            ResponseFactory = _ => leaderUp
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        };
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled:   true,
                role:      "follower",
                leaderUrl: "http://127.0.0.1:9999",
                targets:   [])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(4);
        var sut     = CreateSut(store, channel.Reader, relayHttpClient: httpClient,
            heartbeatInterval: TimeSpan.FromMinutes(10));

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            await Poll.UntilAsync(() => GetFollowerDegraded(sut),
                timeoutMessage: () => "expected the follower to degrade after a failed relay attempt");

            leaderUp = true;

            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult(Time: "12:00:01", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                    Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

            await Poll.UntilAsync(() => !GetFollowerDegraded(sut),
                timeoutMessage: () => "expected the follower to clear degraded state once the " +
                                      "leader became reachable again");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── 3.3: Leader-side relay ingestion + dispatch ordering ────────────────

    [Theory(DisplayName = "FR-065: CanAcceptRelay reflects enabled+role=leader")]
    [InlineData(true,  "leader",   true)]
    [InlineData(false, "leader",   false)]
    [InlineData(true,  "follower", false)]
    public void CanAcceptRelay_ReflectsEnabledAndRole(bool enabled, string role, bool expected)
    {
        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(enabled: enabled, role: role,
                leaderUrl: role == "follower" ? "http://127.0.0.1:9999" : null)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);

        ((IExternalReportingRelayTarget)sut).CanAcceptRelay.Should().Be(expected);
    }

    [Fact(DisplayName = "FR-065: Leader relay endpoint dispatches a follower's batch in order to every enabled target")]
    public async Task EnqueueRelayBatch_DispatchesInOrder()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, role: "leader",
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, heartbeatInterval: TimeSpan.FromMinutes(10));

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            var d1 = WsjtxDatagram.EncodeHeartbeat("Follower1", 3, "1.0", "");
            var d2 = WsjtxDatagram.EncodeDecode("Follower1", new WsjtxDatagram.DecodeFields(
                true, 1000, -5, 0.1, 1500, "~", "CQ Q1TST JO22", false));
            var d3 = WsjtxDatagram.EncodeClear("Follower1");

            ((IExternalReportingRelayTarget)sut).EnqueueRelayBatch("Follower1", [d1, d2, d3]);

            // Capture generously (this leader's own first-tick Heartbeat+Status burst also lands
            // on the same listener — see other tests' "margin" remarks) and filter to the relayed
            // batch's own Id ("Follower1") so this test is robust to that unrelated noise.
            var received = await ReceiveAllAsync(listener, 6, TimeSpan.FromSeconds(3));
            var relayed  = received.Where(d => ReadId(d) == "Follower1").ToList();
            relayed.Should().HaveCount(3);
            relayed[0].Should().BeEquivalentTo(d1, "relayed datagrams must be forwarded byte-identical, in order");
            relayed[1].Should().BeEquivalentTo(d2);
            relayed[2].Should().BeEquivalentTo(d3);
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName =
        "FR-065: A relayed batch is never interleaved with this leader's own concurrent outbound traffic")]
    public async Task EnqueueRelayBatch_NeverInterleavedWithOwnTraffic()
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, role: "leader", instanceId: "OpenWSFZ-Leader",
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(4);
        var sut     = CreateSut(store, channel.Reader, heartbeatInterval: TimeSpan.FromMinutes(10));

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            // Own traffic: two Decode datagrams, individually dispatched (leader's pre-existing
            // per-result cadence, DecodeLoopAsync).
            channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
            [
                new DecodeResult("12:00:00", -5, 0.1, 1500, "CQ Q1AAA JO22",
                    new RegionInfo("EU", "TestLand", false)),
                new DecodeResult("12:00:00", -5, 0.1, 1600, "CQ Q1BBB JO22",
                    new RegionInfo("EU", "TestLand", false)),
            ]));

            // A relayed 3-datagram batch, fired at the same moment — must land on the wire as one
            // uninterrupted contiguous run, never split by either of the two decodes above.
            var r1 = WsjtxDatagram.EncodeHeartbeat("Follower1", 3, "1.0", "");
            var r2 = WsjtxDatagram.EncodeDecode("Follower1", new WsjtxDatagram.DecodeFields(
                true, 2000, -5, 0.1, 1700, "~", "CQ Q1CCC JO22", false));
            var r3 = WsjtxDatagram.EncodeClear("Follower1");
            ((IExternalReportingRelayTarget)sut).EnqueueRelayBatch("Follower1", [r1, r2, r3]);

            // Capture generously: 2 own Decode datagrams + this leader's own first-tick
            // Heartbeat+Status burst (unrelated noise, same "margin" rationale as other tests in
            // this file) + the 3 relayed datagrams.
            var received = await ReceiveAllAsync(listener, 7, TimeSpan.FromSeconds(3));
            received.Should().HaveCountGreaterThanOrEqualTo(5, "2 own Decode datagrams + 3 relayed datagrams");

            // Locate the relayed batch's first datagram and assert the next two are exactly r2, r3
            // — i.e. contiguous, never split by an own-traffic datagram (own Decodes or the
            // unrelated Heartbeat/Status burst) landing in between.
            var startIdx = received.FindIndex(d => d.AsSpan().SequenceEqual(r1));
            startIdx.Should().BeGreaterThanOrEqualTo(0, "the relayed Heartbeat must have been received");
            (startIdx + 2).Should().BeLessThan(received.Count,
                "the relayed batch's remaining two datagrams must also have been received");
            received[startIdx + 1].Should().BeEquivalentTo(r2,
                "the relayed batch's Decode must immediately follow its Heartbeat, uninterrupted");
            received[startIdx + 2].Should().BeEquivalentTo(r3,
                "the relayed batch's Clear must immediately follow its Decode, uninterrupted");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── 4.2: Inbound Halt Tx broadcast to followers ─────────────────────────

    [Fact(DisplayName = "FR-066: Halt Tx aborts the leader and every reachable configured follower")]
    public async Task HaltTx_BroadcastsToConfiguredFollowers()
    {
        var port = GetFreeUdpPort();
        var qso  = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var handler    = new RecordingHttpHandler();
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, role: "leader",
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                followerUrls: ["http://127.0.0.1:8081", "http://127.0.0.1:8082"])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(qso: qso),
            relayHttpClient: httpClient);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var haltTx = BuildHaltTxDatagram();
            await sender.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));
            await qso.Received(1).AbortAsync(Arg.Any<CancellationToken>());

            await Poll.UntilAsync(() => handler.Requests.Count >= 2, timeout: TimeSpan.FromSeconds(5));
            handler.Requests.Select(r => r.Uri).Should().BeEquivalentTo(
                ["http://127.0.0.1:8081/api/v1/tx/abort", "http://127.0.0.1:8082/api/v1/tx/abort"]);
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "FR-066: An unreachable follower does not block Halt Tx on the leader or other followers")]
    public async Task HaltTx_UnreachableFollowerDoesNotBlockLeaderOrOtherFollowers()
    {
        var port = GetFreeUdpPort();
        var qso  = Substitute.For<IQsoController>();
        qso.AbortAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var handler = new RecordingHttpHandler
        {
            ResponseFactory = req => req.RequestUri!.ToString().Contains("8081")
                ? throw new HttpRequestException("connection refused")
                : new HttpResponseMessage(HttpStatusCode.OK),
        };
        var httpClient = new HttpClient(handler);

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, role: "leader",
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                followerUrls: ["http://127.0.0.1:8081", "http://127.0.0.1:8082"])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(qso: qso),
            relayHttpClient: httpClient);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var haltTx = BuildHaltTxDatagram();
            await sender.SendAsync(haltTx, haltTx.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => qso.ReceivedCalls(), nameof(IQsoController.AbortAsync),
                timeout: TimeSpan.FromSeconds(5));
            await qso.Received(1).AbortAsync(Arg.Any<CancellationToken>());

            await Poll.UntilAsync(
                () => handler.Requests.Any(r => r.Uri.Contains("8082")),
                timeout: TimeSpan.FromSeconds(5),
                timeoutMessage: () => "the reachable follower (8082) must still receive its abort " +
                                      "request even though 8081 fails");
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── 5.2: Inbound Reply — v1 scope diagnostic logging ────────────────────

    [Fact(DisplayName =
        "FR-066: Reply for a callsign absent from this leader's own decode batch is logged distinctly")]
    public async Task Reply_CallsignNotInOwnDecodeBatch_LogsDistinctly()
    {
        var port      = GetFreeUdpPort();
        var reply     = Substitute.For<IExternalReplyTarget>();
        var capturing = new CapturingLogger();
        reply.TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: true)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(reply: reply), logger: capturing);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            // This leader's own decode batch contains a different callsign than the one the Reply
            // below names — "Q1TST" is present only in a (hypothetical) follower's decode batch,
            // never in this instance's own.
            var ownBatch = new DecodeBatch(DateTimeOffset.UtcNow,
                [new DecodeResult("12:00:00", -5, 0.1, 1500, "CQ Q1OTHER JO22",
                    new RegionInfo("EU", "TestLand", false))]);
            channel.Writer.TryWrite(ownBatch);
            await Poll.UntilAsync(() => GetLastDecodeBatch(sut) == ownBatch,
                timeoutMessage: () => "the decode loop never processed the seeded own-decode-batch");

            var datagram = BuildReplyDatagram("CQ Q1TST JO22");
            await sender.SendAsync(datagram, datagram.Length, GetInboundEndpoint(sut));

            await Poll.WaitForCallAsync(() => reply.ReceivedCalls(),
                nameof(IExternalReplyTarget.TryEngageAsync), timeout: TimeSpan.FromSeconds(5));

            capturing.HasEntryContaining(LogLevel.Information, "Q1TST").Should().BeTrue();
            capturing.HasEntryContaining(LogLevel.Information,
                "not found in this instance's own current decode batch").Should().BeTrue();
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName =
        "FR-066: The pre-existing \"no callsign extracted\" Reply log path is unchanged by the new diagnostic")]
    public async Task Reply_NoCallsignExtracted_DoesNotLogDecodeBatchDiagnostic()
    {
        var port      = GetFreeUdpPort();
        var reply     = Substitute.For<IExternalReplyTarget>();
        var capturing = new CapturingLogger();

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: true)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(reply: reply), logger: capturing);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            // An empty message: TryExtractCallsign fails before the new decode-batch check is ever
            // reached — the pre-existing "no callsign could be extracted" path.
            var datagram = BuildReplyDatagram("");
            await sender.SendAsync(datagram, datagram.Length, GetInboundEndpoint(sut));

            await Poll.UntilAsync(
                () => capturing.HasEntryContaining(LogLevel.Information, "no callsign could be extracted"),
                timeout: TimeSpan.FromSeconds(5));

            capturing.HasEntryContaining(LogLevel.Information,
                "not found in this instance's own current decode batch").Should().BeFalse(
                "the new diagnostic must not fire on the pre-existing no-callsign-extracted path");
            await reply.DidNotReceive().TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    [Theory(DisplayName =
        "FR-150: A Reply naming a DXpedition or RTTY Roundup row engages nobody: no callsign is extracted, MyCall present or absent")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> -12")]
    [InlineData("Q1OFZ RR73; Q2XYZ <...> -12")]
    [InlineData("Q2XYZ RR73; Q1OFZ <Q3FOX> +04")]
    [InlineData("TU; Q1ABC Q2XYZ R 579 0123")]
    [InlineData("TU; Q2XYZ Q1OFZ 579 0123")]
    [InlineData("Q1ABC Q2XYZ 529 0007")]
    [InlineData("Q1OFZ Q2XYZ R 599 7999")]
    [InlineData("Q1ABC Q2XYZ 579 CA")]
    [InlineData("Q1OFZ Q2XYZ R 599 PEI")]
    public async Task Reply_ContestForm_EngagesNobody(string row)
    {
        var port      = GetFreeUdpPort();
        var reply     = Substitute.For<IExternalReplyTarget>();
        var capturing = new CapturingLogger();

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)],
                honourInboundCommands: true)
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader, BuildServiceProvider(reply: reply), logger: capturing);

        using var cts    = new CancellationTokenSource();
        using var sender = new UdpClient();
        await sut.StartAsync(cts.Token);
        try
        {
            await WaitForInboundBoundAsync(sut);

            var datagram = BuildReplyDatagram(row);
            await sender.SendAsync(datagram, datagram.Length, GetInboundEndpoint(sut));

            await Poll.UntilAsync(
                () => capturing.HasEntryContaining(LogLevel.Information, "no callsign could be extracted"),
                timeout: TimeSpan.FromSeconds(5));

            await reply.DidNotReceive().TryEngageAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── sub-feas-speed-redesign two-stage publish, S3 (j) ───────────────────

    [Fact(DisplayName = "S3(j): a two-batch cycle sends one Decode datagram per decode and NO cycle-level message twice (no Clear, at most one Status)")]
    public async Task TwoBatchCycle_SendsNoCycleLevelMessageTwice()
    {
        // Finding recorded for design.md D9 (read of ExternalReportingService.DecodeLoopAsync): for a LEADER a decode
        // batch produces only Decode datagrams, one per reportable result. Status runs on its own 1 s timer, and
        // Heartbeat on its own interval; neither is tied to a batch, and there is no per-batch Clear. For a FOLLOWER
        // the Status is added to a batch only when changed or due, which a second batch of the same cycle is not.
        // So a second batch cannot repeat a cycle-level message.
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var port = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;

        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, targets: [new ExternalReportingTarget("A", "127.0.0.1", port, true)])
        };
        var store   = new MutableConfigStore(config);
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(store, channel.Reader);
        var region  = new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false);
        var cycle   = DateTimeOffset.UtcNow;

        using var cts = new CancellationTokenSource();
        await sut.StartAsync(cts.Token);
        try
        {
            // Batch 1 (pass-0) then batch 2 (residual), same cycle.
            channel.Writer.TryWrite(new DecodeBatch(cycle,
                [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22", Region: region)]));
            channel.Writer.TryWrite(new DecodeBatch(cycle,
                [new DecodeResult(Time: "12:00:00", Snr: -19, Dt: 0.3, FreqHz: 2100, Message: "CQ Q1UVW EN37", Region: region)]));

            // Heartbeat + Status (timer burst) + two Decodes; leave time for anything extra to show up.
            var received = await ReceiveAllAsync(listener, 10, TimeSpan.FromSeconds(2));
            var types = received.Select(ReadMessageType).ToList();

            types.Count(t => t == WsjtxDatagram.MessageType.Decode).Should().Be(2, "one Decode per decoded row, across both batches");
            types.Count(t => t == WsjtxDatagram.MessageType.Clear).Should().Be(0, "there is no per-batch Clear");
            types.Count(t => t == WsjtxDatagram.MessageType.Status).Should().BeLessOrEqualTo(1,
                "Status is timer-driven for a leader and never repeated by a second batch");
            types.Count(t => t == WsjtxDatagram.MessageType.Heartbeat).Should().BeLessOrEqualTo(1);
        }
        finally
        {
            await sut.StopAsync(CancellationToken.None);
        }
    }

    // ── FR-143 (#195): a leaderUrl that is not an absolute address (T9) ─────

    [Theory(DisplayName = "FR-143: T9: a bad leaderUrl or a throwing send degrades to direct send, and stopping does not throw")]
    [InlineData("192.0.2.10:8080", false)]
    [InlineData("-nd", false)]
    [InlineData("http://192.0.2.10:8080", true)]   // a good address whose send throws InvalidOperationException
    public async Task Follower_BadLeaderOrThrowingSend_DegradesAndStops(string leaderUrl, bool sendThrows)
    {
        using var listener = new UdpClient(0, AddressFamily.InterNetwork);
        var targetPort = ((IPEndPoint)listener.Client.LocalEndPoint!).Port;
        var handler = new RecordingHttpHandler
        {
            ResponseFactory = _ => sendThrows ? throw new InvalidOperationException("boom") : null,
        };
        var config = new AppConfig() with
        {
            ExternalReporting = new ExternalReportingConfig(
                enabled: true, role: "follower", leaderUrl: leaderUrl,
                targets: [new ExternalReportingTarget("A", "127.0.0.1", targetPort, true)],
                instanceId: "OpenWSFZ-Follower"),
        };
        var logger  = new CapturingLogger();
        var channel = Channel.CreateBounded<DecodeBatch>(2);
        var sut     = CreateSut(new MutableConfigStore(config), channel.Reader,
            relayHttpClient: new HttpClient(handler), logger: logger);

        await sut.StartAsync(CancellationToken.None);
        channel.Writer.TryWrite(new DecodeBatch(DateTimeOffset.UtcNow,
            [new DecodeResult(Time: "12:00:00", Snr: -5, Dt: 0.1, FreqHz: 1500, Message: "CQ Q1TST JO22",
                Region: new RegionInfo(Continent: "EU", Entity: "TestLand", Synthetic: false))]));

        var received = await ReceiveAllAsync(listener, 2, TimeSpan.FromSeconds(5));
        received.Should().NotBeEmpty("the datagrams go direct");

        await FluentActions.Awaiting(() => sut.StopAsync(CancellationToken.None)).Should().NotThrowAsync();

        logger.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains("degrading to direct send"))
              .Should().Be(1);
        logger.Entries.Count(e => e.Message.Contains("not an absolute http(s) address"))
              .Should().Be(sendThrows ? 0 : 1, "one Warning per distinct bad value");
        if (!sendThrows) handler.Requests.Should().BeEmpty("nothing is posted to a bad address");
    }
}
