using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Audio;
using System.Net;

namespace OpenWSFZ.Web;

/// <summary>
/// Manages all active WebSocket connections and handles per-connection lifecycle.
///
/// Each connection runs a loop that:
///   - Sends an initial <c>status</c> event on connect.
///   - Sends a <c>heartbeat</c> event every 5 seconds (carrying <c>audioActive</c>).
///   - Receives and discards incoming frames until the client closes.
///
/// The static <see cref="BroadcastDecodes"/> method sends a <c>decode</c> event
/// to every currently-open connection.  Connections that cannot accept the frame
/// within 1 second are closed and removed.
///
/// <para>
/// A per-socket <see cref="SemaphoreSlim"/>(1,1) serialises all <c>SendAsync</c> calls
/// on the same socket, preventing concurrent-send violations when heartbeat and broadcast
/// decode events overlap (required for WAV fixture tests and any high-throughput scenario).
/// </para>
/// </summary>
internal static class WebSocketHub
{
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SendTimeout        = TimeSpan.FromSeconds(1);

    // Thread-safe set of all active connections.
    // Value is the app-scope ID assigned when the connection's WebApp.Create was called,
    // so AbortAll(scope) can target only the connections belonging to a specific app instance.
    // This prevents a test-infrastructure app (e.g. WebApplicationFactory) from aborting
    // sockets owned by a different app instance sharing the same static hub.
    private static readonly ConcurrentDictionary<WebSocket, Guid> ActiveSockets = new();

    // Per-socket send serialiser: SemaphoreSlim(1,1) ensures at most one SendAsync
    // is in-flight on any given socket at any time.
    private static readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> SendLocks = new();

    // Static logger for the fire-and-forget BroadcastDecodes path.
    // Initialised by WebApp.Create after the DI container is built (via SetBroadcastLogger).
    private static ILogger _broadcastLogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    /// <summary>
    /// Sets the logger used by the static <see cref="BroadcastDecodes"/> path.
    /// Called once at application start from <c>WebApp.Create</c>.
    /// </summary>
    internal static void SetBroadcastLogger(ILogger logger) => _broadcastLogger = logger;

    // ── Auth frame validation (SEC-002B) ──────────────────────────────────────

    /// <summary>
    /// Authenticates a non-loopback WebSocket connection by expecting a
    /// <c>{"type":"auth","key":"..."}</c> frame as the very first message.
    /// <para>
    /// Called from the <c>/api/v1/ws</c> MapGet handler in <see cref="WebApp.Create"/>
    /// immediately after <see cref="System.Net.WebSockets.WebSocket.AcceptWebSocketAsync()"/>
    /// completes, but only for connections whose <c>RemoteIpAddress</c> is not loopback.
    /// </para>
    /// <para>
    /// Closes the socket with application-defined close code 4001 and returns <c>false</c>
    /// when the frame is absent (timeout), malformed (wrong type or missing key), or
    /// carries an invalid key according to <paramref name="authPolicy"/>.
    /// Loopback connections bypass this method entirely at the call site.
    /// </para>
    /// </summary>
    /// <param name="ws">Accepted WebSocket (not yet registered in the hub).</param>
    /// <param name="authPolicy">The active auth policy to validate the key against.</param>
    /// <param name="ct">Cancellation token tied to the HTTP request lifetime.</param>
    /// <returns><c>true</c> if authentication succeeded; <c>false</c> if the socket was closed.</returns>
    internal static async Task<bool> AuthenticateViaFrameAsync(
        WebSocket ws, IAuthPolicy authPolicy, CancellationToken ct)
    {
        const WebSocketCloseStatus InvalidAuth    = (WebSocketCloseStatus)4001;
        const int  AuthTimeoutMs                 = 5_000;
        const int  MaxAuthFrameBytes             = 4_096; // guard against oversized frames

        // timeoutTask is created once and reused across all loop iterations so that the
        // 5-second budget is shared, not reset per fragment.
        var timeoutTask = Task.Delay(AuthTimeoutMs, ct);

        // Use Task.WhenAny rather than a linked CancellationToken for the timeout.
        // Cancelling a ReceiveAsync via CT causes ManagedWebSocket to call Abort(),
        // dropping the TCP connection without a WS close frame.  Keeping the socket
        // Open while the delay fires lets us call CloseAsync(4001, …) cleanly.
        var buffer = new byte[512];
        using var ms = new System.IO.MemoryStream(capacity: 128);
        bool firstFragment = true;

        WebSocketReceiveResult result;
        do
        {
            var receiveTask = ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

            if (await Task.WhenAny(receiveTask, timeoutTask) == timeoutTask)
            {
                await TryCloseAsync(ws, InvalidAuth, "Authentication timeout", ct);
                return false;
            }

            try
            {
                result = await receiveTask;
            }
            catch (WebSocketException)
            {
                // Connection dropped before auth frame arrived.
                return false;
            }
            catch (OperationCanceledException)
            {
                // Server shutdown.
                return false;
            }

            // Only check the message type on the first fragment. .NET's WebSocket API
            // reports the same Text/Binary MessageType on every fragment of a message
            // (there is no distinct "continuation" value), so this guard would be
            // equally correct if re-checked every iteration — it is skipped after the
            // first fragment purely to avoid redundant work.
            if (firstFragment && result.MessageType != WebSocketMessageType.Text)
            {
                await TryCloseAsync(ws, InvalidAuth, "Authentication required", ct);
                return false;
            }
            firstFragment = false;

            // Size guard: reject oversized frames before accumulating bytes.
            if (ms.Length + result.Count > MaxAuthFrameBytes)
            {
                await TryCloseAsync(ws, InvalidAuth, "Authentication required", ct);
                return false;
            }

            ms.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        WsAuthFrame? frame;
        try
        {
            frame = JsonSerializer.Deserialize(
                ms.ToArray().AsSpan(),
                AppJsonContext.Default.WsAuthFrame);
        }
        catch (JsonException)
        {
            frame = null;
        }

        if (frame is null ||
            !string.Equals(frame.Type, "auth", StringComparison.Ordinal) ||
            string.IsNullOrEmpty(frame.Key))
        {
            await TryCloseAsync(ws, InvalidAuth, "Authentication required", ct);
            return false;
        }

        // Validate the key using the active auth policy.
        // Pass remoteIp = null so the loopback bypass is not triggered —
        // the call site already confirmed the connection is non-loopback.
        if (!authPolicy.IsAuthorized(remoteIp: null, apiKeyHeader: frame.Key, keyQueryParam: null))
        {
            await TryCloseAsync(ws, InvalidAuth, "Authentication failed", ct);
            return false;
        }

        return true;
    }

    private static async Task TryCloseAsync(
        WebSocket ws, WebSocketCloseStatus status, string description, CancellationToken ct)
    {
        if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                using var closeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                closeCts.CancelAfter(TimeSpan.FromSeconds(2));
                await ws.CloseAsync(status, description, closeCts.Token);
            }
            catch { /* best-effort */ }
        }
    }

    /// <summary>
    /// Aborts all currently-open WebSocket connections that belong to the given
    /// <paramref name="scope"/> (i.e., the connections accepted by the <see cref="WebApp"/>
    /// instance that was created with that scope ID).
    ///
    /// <para>
    /// Called at the start of application shutdown so the browser UI goes dark at once,
    /// rather than continuing to receive heartbeats for the duration of the shutdown sequence.
    /// The scope guard prevents a test-infrastructure app (e.g. <c>WebApplicationFactory</c>)
    /// from accidentally aborting sockets owned by a concurrently-running integration-test server.
    /// </para>
    ///
    /// Each connection's <see cref="HandleAsync"/> loop detects the aborted socket state via
    /// <see cref="ReceiveUntilCloseAsync"/> and exits without attempting a graceful close handshake.
    /// </summary>
    internal static void AbortAll(Guid scope)
    {
        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;
            try { ws.Abort(); } catch { /* best-effort */ }
        }
    }

    // ── Socket registration ───────────────────────────────────────────────────

    private static void RegisterSocket(WebSocket ws, Guid scope)
    {
        ActiveSockets.TryAdd(ws, scope);
        SendLocks.TryAdd(ws, new SemaphoreSlim(1, 1));
    }

    private static void UnregisterSocket(WebSocket ws)
    {
        ActiveSockets.TryRemove(ws, out _);
        if (SendLocks.TryRemove(ws, out var sem))
            sem.Dispose();
    }

    // ── Per-connection handler ────────────────────────────────────────────────

    /// <summary>
    /// Handles a single WebSocket connection: sends the initial status event, then
    /// pumps heartbeats every 5 seconds until the client disconnects or <paramref name="ct"/>
    /// is cancelled.
    /// </summary>
    /// <param name="ws">Accepted WebSocket.</param>
    /// <param name="configStore">Config store for the initial status event.</param>
    /// <param name="captureHealth">
    /// Daemon-lifetime capture-health ticker (capture-stall-detection-unattended #188,
    /// design.md Decisions 1/6). This connection's loop is a pure reader of
    /// <see cref="CaptureHealthMonitor.Current"/> — it must not itself consume
    /// <c>DataFlowMonitor</c>/<c>AudioActivityMonitor</c> state or tick the watchdog (that
    /// over-ticked the shared watchdog once per connected client before this change). May be
    /// <c>null</c> in tests that don't wire up capture — every surface then reports
    /// <see cref="CaptureHealthSnapshot.Empty"/>.
    /// </param>
    /// <param name="logger">Per-connection logger.</param>
    /// <param name="scope">
    /// App-instance scope ID generated by <see cref="WebApp.Create"/>.
    /// Tagged on the socket so <see cref="AbortAll(Guid)"/> can target only this app's connections.
    /// </param>
    /// <param name="shimVersion">
    /// The native FT8 decoder shim's actual loaded ABI version, forwarded from
    /// <see cref="WebApp.Create"/> and included in the initial <c>status</c> event
    /// (daemon-status-visibility). Defaults to 0 when the caller does not supply one.
    /// </param>
    /// <param name="hashTableRejectCount">
    /// Snapshot of the native hash-table reject count at connection time, forwarded from
    /// <see cref="WebApp.Create"/> and included in the initial <c>status</c> event
    /// (f-005-hash-table-saturation-diagnostic). A live value is served on
    /// <c>GET /api/v1/status</c>; this is a point-in-time snapshot for the WS handshake.
    /// Defaults to 0 when the caller does not wire up the native shim.
    /// </param>
    /// <param name="cycleArchiveDroppedCycles">
    /// Snapshot of the cycle audio archive's dropped-cycle count at connection time, forwarded
    /// from <see cref="WebApp.Create"/> and included in the initial <c>status</c> event
    /// (<c>cycle-audio-archive</c> capability). A live value is served on
    /// <c>GET /api/v1/status</c>; this is a point-in-time snapshot for the WS handshake.
    /// Defaults to 0 when the caller does not wire up the archive.
    /// </param>
    /// <param name="captureLoss">
    /// Snapshot of the capture-loss counters at connection time (capture-loss-instrument), included
    /// in the initial <c>status</c> event; a live value is served on <c>GET /api/v1/status</c>.
    /// </param>
    /// <param name="lastChunkAgeMs">
    /// Snapshot of <c>DataFlowMonitor.LastChunkAgeMs</c> at connection time (FR-068,
    /// capture-stall-detection-unattended #188), included in the initial <c>status</c> event.
    /// Computed by the caller from a monotonic clock, not stored on
    /// <see cref="CaptureHealthSnapshot"/> itself (design D2) — same point-in-time-snapshot
    /// convention as <paramref name="hashTableRejectCount"/> above; a live value is served on
    /// <c>GET /api/v1/status</c>.
    /// </param>
    /// <param name="captureRecovery">
    /// Capture-recovery counters (capture-device-reresolution #187, design.md Decision 5;
    /// FR-072). May be <c>null</c> in tests that don't wire up capture — every surface then
    /// reports <c>"Idle"</c>/all-zero, matching <paramref name="captureHealth"/>'s null fallback.
    /// </param>
    /// <param name="deviceConfiguredAndDecodingEnabled">
    /// Point-in-time snapshot of whether a capture device is configured and decoding is enabled
    /// (FR-072's <c>"Idle"</c> condition) — computed by the caller from <see cref="IConfigStore"/>,
    /// same point-in-time-snapshot convention as <paramref name="hashTableRejectCount"/> above.
    /// </param>
    /// <param name="ct">Cancellation token tied to the HTTP request lifetime.</param>
    public static async Task HandleAsync(
        WebSocket ws,
        IConfigStore configStore,
        CaptureHealthMonitor? captureHealth,
        ICatState? catState,
        ILogger logger,
        Guid scope,
        int shimVersion,
        int hashTableRejectCount,
        long cycleArchiveDroppedCycles,
        CaptureLossSnapshot captureLoss,
        int? lastChunkAgeMs,
        CaptureRecoveryState? captureRecovery,
        bool deviceConfiguredAndDecodingEnabled,
        CancellationToken ct,
        string? pttMethodRunning = null,
        bool remoteAccessRestartDue = false)
    {
        RegisterSocket(ws, scope);
        logger.LogInformation("WebSocket connection accepted.");

        try
        {
            var statusMsg = BuildStatusMessage(
                configStore, captureHealth, catState, shimVersion, hashTableRejectCount, cycleArchiveDroppedCycles,
                captureLoss, lastChunkAgeMs, captureRecovery, deviceConfiguredAndDecodingEnabled, pttMethodRunning,
                remoteAccessRestartDue);

            await SendStatusAsync(ws, statusMsg, ct);

            using var timer     = new PeriodicTimer(HeartbeatInterval);
            var       receiveTask = ReceiveUntilCloseAsync(ws, ct);

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var timerTask = timer.WaitForNextTickAsync(ct).AsTask();
                    var completed = await Task.WhenAny(timerTask, receiveTask);

                    if (completed == receiveTask || ws.State != WebSocketState.Open)
                        break;

                    // design.md Decision 6: this connection is a pure reader — it consumes no
                    // monitor state and ticks no watchdog. It sends the daemon-lifetime
                    // CaptureHealthMonitor's latest published snapshot, which may therefore be
                    // up to one window (5 s) old. That is accepted: the value was already a
                    // window-old aggregate before this change. The Heartbeat: log line itself
                    // moved to the ticker (CaptureHealthMonitor.TickOnceAsync) — it is written
                    // once per window regardless of client count, not once per connection.
                    var snapshot = captureHealth?.Current ?? CaptureHealthSnapshot.Empty;

                    var heartbeatMsg = new WsHeartbeatMessage(
                        Type:    "heartbeat",
                        Payload: new HeartbeatPayload(
                            AudioActive:   snapshot.AudioActive,
                            CaptureActive: snapshot.CaptureActive));

                    await SendHeartbeatAsync(ws, heartbeatMsg, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (WebSocketException)
                {
                    break;
                }
            }
        }
        finally
        {
            logger.LogInformation("WebSocket connection closed.");
            UnregisterSocket(ws);

            if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                try
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server shutdown", default);
                }
                catch { /* best-effort */ }
            }
        }
    }

    // ── Status and state notices (FR-130) ─────────────────────────────────────

    /// <summary>The <c>status</c> frame, for a new connection and after a configuration change.</summary>
    internal static WsMessage BuildStatusMessage(
        IConfigStore configStore, CaptureHealthMonitor? captureHealth, ICatState? catState, int shimVersion,
        int hashTableRejectCount, long cycleArchiveDroppedCycles, CaptureLossSnapshot captureLoss, int? lastChunkAgeMs,
        CaptureRecoveryState? captureRecovery, bool deviceConfiguredAndDecodingEnabled,
        string? pttMethodRunning = null,
        bool remoteAccessRestartDue = false)
    {
        // Built from the same sources as GET /api/v1/status. captureActive/audioActive both come from the
        // daemon-lifetime CaptureHealthMonitor's latest snapshot (capture-stall-detection-
        // unattended #188, design.md Decision 6) — the same source GET /api/v1/status reads,
        // so both surfaces agree from the very first frame. This fixes the previous
        // IsCapturing stand-in for audioActive (WebSocketHub.cs:301 before this change).
        var initialSnapshot = captureHealth?.Current ?? CaptureHealthSnapshot.Empty;
        var effectiveFreq = WebApp.ResolveEffectiveFrequency(catState, configStore.Current);
        var txCfg     = configStore.Current.Tx ?? new TxConfig();
        var status    = new DaemonStatus(
            State:               "Running",
            Version:             AssemblyVersion.Get(),
            AudioDevice:         configStore.Current.AudioDeviceFriendlyName ?? configStore.Current.AudioDeviceId,
            CaptureActive:       initialSnapshot.CaptureActive,
            AudioActive:         initialSnapshot.AudioActive,
            DecodingEnabled:     configStore.Current.DecodingEnabled,
            DialFrequencyMHz:    effectiveFreq,
            CatConnectionStatus: catState?.Status.ToString() ?? "Disabled",
            RxAudioOffsetHz:     txCfg.RxAudioOffsetHz,
            TxAudioOffsetHz:     txCfg.TxAudioOffsetHz,
            HoldTxFreq:          txCfg.HoldTxFreq,
            ShimVersion:         shimVersion,
            HashTableRejectCount: hashTableRejectCount,
            CycleArchiveDroppedCycles: cycleArchiveDroppedCycles,
            CaptureOverrunCount: captureLoss.OverrunCount,
            CaptureChannelDroppedChunks: captureLoss.ChannelDroppedChunks,
            DataFlowing:         initialSnapshot.DataFlowing,
            LastChunkAgeMs:      lastChunkAgeMs,
            WatchdogRestartCount: captureHealth?.WatchdogRestartCount ?? 0,
            // capture-device-reresolution #187 (FR-072): same source GET /api/v1/status reads.
            // initialSnapshot.CaptureActive stands in for the live CaptureManager.IsCapturing
            // here — it already mirrors it as of the ticker's last window (#188).
            CaptureState: captureRecovery?.DeriveCaptureState(
                deviceConfiguredAndDecodingEnabled, initialSnapshot.CaptureActive) ?? "Idle",
            CaptureRestartCount: captureRecovery?.CaptureRestartCount ?? 0,
            ConsecutiveCaptureFailures: captureRecovery?.ConsecutiveCaptureFailures ?? 0,
            LastCaptureError: captureRecovery?.LastCaptureError)
        {
            TransmitAllowed = txCfg.TransmitAllowed,
            CatReason       = catState?.Reason,
            CatPttNote      = catState?.PttNote,
            PttMethodRunning = pttMethodRunning,
            RemoteAccessRestartDue = remoteAccessRestartDue,
        };
        return new WsMessage(Type: "status", Payload: status);
    }

    /// <summary>Sends a <c>status</c> frame to every connection of one app instance.</summary>
    internal static Task BroadcastStatus(Guid scope, WsMessage status)
        => BroadcastToScope(scope, JsonSerializer.Serialize(status, AppJsonContext.Default.WsMessage));

    /// <summary>
    /// Tells every page of one app instance that shared state changed (FR-130). The frame carries nothing:
    /// the pages fetch what they need through the authenticated endpoints.
    /// </summary>
    internal static Task BroadcastStateChanged(Guid scope)
        => BroadcastToScope(scope, JsonSerializer.Serialize(
            new WsStateChangedMessage("stateChanged"), AppJsonContext.Default.WsStateChangedMessage));

    /// <summary>
    /// Tells every page of one app instance that the palette in use, or which one is in use, changed (FR-144).
    /// The frame carries no colours: the pages fetch the CSS through the authenticated endpoint.
    /// </summary>
    internal static Task BroadcastPaletteChanged(Guid scope)
        => BroadcastToScope(scope, JsonSerializer.Serialize(
            new WsPaletteChangedMessage("paletteChanged"), AppJsonContext.Default.WsPaletteChangedMessage));

    /// <summary>A QSO was logged from a page: other pages close their log dialog for it (FR-130).</summary>
    internal static Task BroadcastQsoLogged(Guid scope, string callsign, string startUtc)
        => BroadcastToScope(scope, JsonSerializer.Serialize(
            new WsQsoLoggedMessage("qsoLogged", callsign, startUtc), AppJsonContext.Default.WsQsoLoggedMessage));

    private static Task BroadcastToScope(Guid scope, string json)
    {
        if (ActiveSockets.IsEmpty) return Task.CompletedTask;
        var segment = new ArraySegment<byte>(Encoding.UTF8.GetBytes(json));
        var tasks   = new List<Task>(ActiveSockets.Count);
        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;
            tasks.Add(SendWithTimeoutAsync(ws, segment));
        }
        return Task.WhenAll(tasks);
    }

    // ── Broadcast ────────────────────────────────────────────────────────────

    /// <summary>
    /// True when at least one WebSocket client is currently connected.
    /// Used to gate FFT computation and serialisation when no clients exist.
    /// </summary>
    internal static bool HasClients => !ActiveSockets.IsEmpty;

    /// <summary>
    /// Broadcasts a <c>spectrum</c> event carrying the given magnitude bins to all
    /// currently connected WebSocket clients. Stale connections are closed and removed.
    /// </summary>
    /// <param name="bins">
    /// Array of 512 integers in [0, 255], mapping 0–2994 Hz frequency bins.
    /// </param>
    internal static void BroadcastSpectrum(Guid scope, int[] bins)
    {
        if (ActiveSockets.IsEmpty) return;
        var msg     = new WsSpectrumMessage(Type: "spectrum", Payload: bins);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsSpectrumMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as BroadcastDecodes
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts a <c>decode</c> event to all WebSocket clients connected to the
    /// <see cref="WebApp"/> instance identified by <paramref name="scope"/>.
    /// Stale connections (those that cannot accept the frame within 1 second) are closed
    /// and removed silently.  Concurrent calls from the decode pump are safe: each socket
    /// has its own send semaphore that serialises overlapping sends.
    ///
    /// <para>
    /// The scope guard matches the pattern already used in <see cref="AbortAll"/> and
    /// <see cref="BroadcastCatStatus"/> (N6): only sockets whose registered scope equals
    /// <paramref name="scope"/> receive the frame.  This prevents a test-infrastructure
    /// app (e.g. a <c>WebApplicationFactory</c>-backed test host) from broadcasting decode
    /// events into a concurrently-running integration-test server's sockets.
    /// </para>
    /// </summary>
    /// <returns>
    /// A <see cref="Task"/> that completes when all per-socket sends have finished (or been
    /// dropped due to timeout).  Production callers may discard the task for fire-and-forget
    /// behaviour; test callers should await it to avoid the race between the send completing
    /// and the assertion reading the frame.
    /// </returns>
    public static Task BroadcastDecodes(Guid scope, IReadOnlyList<DecodeResult> results)
    {
        if (ActiveSockets.IsEmpty) return Task.CompletedTask;

        var msg   = new WsDecodeMessage(Type: "decode", Payload: [.. results]);
        var json  = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsDecodeMessage);
        var bytes = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        var tasks = new List<Task>(ActiveSockets.Count);
        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as BroadcastCatStatus
            tasks.Add(SendWithTimeoutAsync(ws, segment));
        }

        return Task.WhenAll(tasks);
    }

    /// <summary>
    /// Broadcasts a <c>cat_status</c> event to all WebSocket clients connected to the
    /// <see cref="WebApp"/> instance identified by <paramref name="scope"/> (FR-033, D5).
    ///
    /// <para>
    /// The scope guard matches the pattern already used in <see cref="AbortAll"/>:
    /// only sockets whose registered scope equals <paramref name="scope"/> receive the
    /// frame.  This prevents <c>CatPollingService</c> instances from one in-process
    /// <c>WebApp</c> (e.g. a <c>WebApplicationFactory</c> test host) from broadcasting
    /// to sockets belonging to a concurrently running integration-test server.
    /// </para>
    /// </summary>
    internal static void BroadcastCatStatus(
        Guid scope, CatConnectionStatus status, double? dialFrequencyMHz, RigStatusFields? rig = null,
        string? reason = null, string? pttNote = null)
    {
        if (ActiveSockets.IsEmpty) return;

        var payload = new CatStatusPayload(
            status.ToString(), dialFrequencyMHz,
            rig?.RfPowerWatts, rig?.RfPowerFraction, rig?.Mode, rig?.StateAgeMs,
            rig?.LaunchState, rig?.RestartCount, reason, pttNote);
        var msg     = new WsCatStatusMessage(Type: "cat_status", Payload: payload);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsCatStatusMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as AbortAll
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts a <c>txState</c> event to all WebSocket clients connected to the
    /// <see cref="WebApp"/> instance identified by <paramref name="scope"/> (FR-047).
    ///
    /// <para>
    /// The scope guard matches the pattern already used in <see cref="AbortAll"/> and
    /// <see cref="BroadcastCatStatus"/> (N6): only sockets whose registered scope equals
    /// <paramref name="scope"/> receive the frame.  Superseded reasoning: TX state is
    /// daemon-global in production (there is only one QSO controller per process), but the
    /// unscoped broadcast still reached other <see cref="WebApp"/> instances sharing the same
    /// static hub within a single test process, causing cross-test WebSocket contamination.
    /// </para>
    /// </summary>
    /// <param name="state">Raw enum name from <c>QsoState</c> or <c>CallerState</c>.</param>
    /// <param name="role"><c>"answerer"</c> or <c>"caller"</c>.</param>
    /// <param name="keying">
    /// Current value of <c>IQsoController.Keying</c> — true only while the publishing
    /// controller is inside its <c>TransmitAsync</c> helper's <c>KeyDownAsync</c> call.
    /// Drives <c>#tx-enable-btn</c>'s bright-red/dark-red colour (dev-task
    /// 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A).
    /// </param>
    /// <param name="abortReason">
    /// Human-readable abort reason, or <c>null</c> for normal QSO completion and routine
    /// Idle pushes. Non-null only for abnormal terminations (FR-UX-002).
    /// </param>
    /// <param name="lastTxMessage">
    /// Current value of <c>IQsoController.LastTxMessage</c> — the exact text of the most
    /// recently transmitted message, or <c>null</c> if nothing has been transmitted yet
    /// (fix-tx-transcript-real-message, TX-D05).
    /// </param>
    internal static void BroadcastTxState(
        Guid    scope,
        string  state,
        string  role,
        string? partner,
        bool    autoAnswerEnabled,
        bool    keying,
        string? abortReason = null,
        string? lastTxMessage = null)
    {
        if (ActiveSockets.IsEmpty) return;

        var msg     = new WsTxStateMessage(Type: "txState", Role: role, State: state,
                                           Partner: partner, AutoAnswerEnabled: autoAnswerEnabled,
                                           Keying: keying, AbortReason: abortReason,
                                           LastTxMessage: lastTxMessage);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsTxStateMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as BroadcastCatStatus
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts an <c>audioOffset</c> event to all WebSocket clients connected to the
    /// <see cref="WebApp"/> instance identified by <paramref name="scope"/>.
    /// Called when the operator updates the RX/TX cursor positions (via the waterfall or
    /// the <c>POST /api/v1/audio-offset</c> endpoint) or when the QSO answerer
    /// auto-updates the TX cursor (Hold TX = OFF, CQ answered).
    ///
    /// <para>
    /// The scope guard matches the pattern already used in <see cref="AbortAll"/> and
    /// <see cref="BroadcastCatStatus"/> (N6): only sockets whose registered scope equals
    /// <paramref name="scope"/> receive the frame.  This prevents a test-infrastructure
    /// app (e.g. a <c>WebApplicationFactory</c>-backed test host) from broadcasting audio-offset
    /// events into a concurrently-running integration-test server's sockets.
    /// </para>
    /// </summary>
    internal static void BroadcastAudioOffset(Guid scope, int rxHz, int txHz, bool holdTxFreq)
    {
        if (ActiveSockets.IsEmpty) return;

        var payload = new AudioOffsetPayload(rxHz, txHz, holdTxFreq);
        var msg     = new WsAudioOffsetMessage(Type: "audioOffset", Payload: payload);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsAudioOffsetMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as BroadcastCatStatus
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts a <c>decodeFilterChanged</c> event to all WebSocket clients connected to the
    /// <see cref="WebApp"/> instance identified by <paramref name="scope"/>
    /// (<c>decode-panel-filtering</c> capability, design.md Decision 3). Pushed whenever
    /// <c>POST /api/v1/decode-filter</c> replaces the daemon's current
    /// <see cref="DecodeFilterState"/>, so every connected tab's popup and rendered table can
    /// update immediately — including the tab that issued the POST.
    ///
    /// <para>
    /// The scope guard matches the pattern already used in <see cref="AbortAll"/> and
    /// <see cref="BroadcastAudioOffset"/> (N6): only sockets whose registered scope equals
    /// <paramref name="scope"/> receive the frame.
    /// </para>
    /// </summary>
    internal static void BroadcastDecodeFilterChanged(Guid scope, DecodeFilterState state)
    {
        if (ActiveSockets.IsEmpty) return;

        var msg     = new WsDecodeFilterMessage(Type: "decodeFilterChanged", Payload: state);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsDecodeFilterMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;   // scope guard — same pattern as BroadcastAudioOffset
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts a <c>noise</c> event (NOISE-HUM, FR-187): the level and hum numbers of one measured window. Same scope guard as
    /// <see cref="BroadcastDecodeFilterChanged"/>; numbers only.
    /// </summary>
    internal static void BroadcastNoise(Guid scope, NoiseLevelRow row)
    {
        if (ActiveSockets.IsEmpty) return;

        var msg     = new WsNoiseMessage(Type: "noise", Payload: row);
        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsNoiseMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, socketScope) in ActiveSockets)
        {
            if (socketScope != scope) continue;
            _ = SendWithTimeoutAsync(ws, segment);
        }
    }

    /// <summary>
    /// Broadcasts a <c>qsoReview</c> event to all currently connected WebSocket clients.
    /// Called when the state machine enters <c>Tx73</c> (answerer) or <c>TxRr73</c> (caller)
    /// and <c>tx.qsoConfirmation</c> is <c>true</c>.  The browser opens the confirmation dialog
    /// on receipt (qso-log-dialog).
    /// </summary>
    internal static void BroadcastQsoResent(WsQsoResentMessage msg)
    {
        if (ActiveSockets.IsEmpty) return;

        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsQsoResentMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, _) in ActiveSockets)
            _ = SendWithTimeoutAsync(ws, segment);
    }

    internal static void BroadcastQsoReview(WsQsoReviewMessage msg)
    {
        if (ActiveSockets.IsEmpty) return;

        var json    = JsonSerializer.Serialize(msg, AppJsonContext.Default.WsQsoReviewMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        foreach (var (ws, _) in ActiveSockets)
            _ = SendWithTimeoutAsync(ws, segment);
    }

    private static async Task SendWithTimeoutAsync(WebSocket ws, ArraySegment<byte> data)
    {
        if (ws.State != WebSocketState.Open) return;
        if (!SendLocks.TryGetValue(ws, out var sem)) return;

        using var cts = new CancellationTokenSource(SendTimeout);

        // Acquire the per-socket send lock with the same timeout budget.
        try
        {
            await sem.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Timed out waiting for the lock (another send is stuck).
            // Abort immediately — CloseAsync with default CT would block indefinitely
            // on an already-unresponsive socket (R2).
            _broadcastLogger.LogWarning("WebSocket send timeout waiting for lock — dropping connection.");
            UnregisterSocket(ws);
            try { ws.Abort(); } catch { /* best-effort */ }
            return;
        }
        catch (ObjectDisposedException)
        {
            // Socket was unregistered and semaphore disposed between TryGetValue and WaitAsync.
            return;
        }

        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.SendAsync(data, WebSocketMessageType.Text, endOfMessage: true, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Send itself timed out — abort immediately rather than attempting a
            // graceful close handshake on an already-unresponsive socket (R2).
            _broadcastLogger.LogWarning("WebSocket send timed out during broadcast — dropping connection.");
            UnregisterSocket(ws);
            try { ws.Abort(); } catch { /* best-effort */ }
        }
        catch (WebSocketException ex)
        {
            _broadcastLogger.LogDebug(ex, "WebSocket exception during broadcast — removing connection.");
            UnregisterSocket(ws);
        }
        finally
        {
            try { sem.Release(); } catch (ObjectDisposedException) { /* already disposed on unregister */ }
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task SendStatusAsync(WebSocket ws, WsMessage message, CancellationToken ct)
    {
        if (!SendLocks.TryGetValue(ws, out var sem)) return;

        var json    = JsonSerializer.Serialize(message, AppJsonContext.Default.WsMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        try
        {
            await sem.WaitAsync(ct);
        }
        catch (OperationCanceledException) { return; }
        catch (ObjectDisposedException)    { return; }

        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.SendAsync(segment, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        finally
        {
            try { sem.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private static async Task SendHeartbeatAsync(WebSocket ws, WsHeartbeatMessage message, CancellationToken ct)
    {
        if (!SendLocks.TryGetValue(ws, out var sem)) return;

        var json    = JsonSerializer.Serialize(message, AppJsonContext.Default.WsHeartbeatMessage);
        var bytes   = Encoding.UTF8.GetBytes(json);
        var segment = new ArraySegment<byte>(bytes);

        try
        {
            await sem.WaitAsync(ct);
        }
        catch (OperationCanceledException) { return; }
        catch (ObjectDisposedException)    { return; }

        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.SendAsync(segment, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        finally
        {
            try { sem.Release(); } catch (ObjectDisposedException) { }
        }
    }

    private static async Task ReceiveUntilCloseAsync(WebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[256];
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            if (result.MessageType == WebSocketMessageType.Close)
                return;
        }
    }
}
