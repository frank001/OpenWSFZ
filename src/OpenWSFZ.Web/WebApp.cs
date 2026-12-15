using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Audio;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenWSFZ.Web;

/// <summary>
/// Factory for the ASP.NET Core web application.
/// Called by <c>OpenWSFZ.Daemon</c> in production and by test fixtures directly.
/// </summary>
public static class WebApp
{
    /// <summary>
    /// Creates and configures a <see cref="WebApplication"/> bound to
    /// <paramref name="port"/> via the supplied <see cref="IBindPolicy"/>.
    /// Pass <paramref name="port"/><c> = 0</c> for an OS-assigned ephemeral port
    /// (used by tests).
    /// </summary>
    /// <param name="port">Port to bind on. 0 = OS-assigned ephemeral port.</param>
    /// <param name="bindPolicy">Optional bind policy override (tests may supply a passthrough).</param>
    /// <param name="configStore">
    /// <see cref="IConfigStore"/> to register as a singleton.
    /// Defaults to an in-memory store backed by a default <see cref="AppConfig"/>.
    /// </param>
    /// <param name="audioProvider">
    /// <see cref="IAudioDeviceProvider"/> to register as a singleton.
    /// Defaults to <see cref="InMemoryAudioDeviceProvider"/> (empty list).
    /// </param>
    /// <param name="shimVersion">
    /// The native FT8 decoder shim's actual loaded ABI version, surfaced as
    /// <see cref="DaemonStatus.ShimVersion"/> on <c>GET /api/v1/status</c> and the initial
    /// WebSocket <c>status</c> event (daemon-status-visibility). Callers should read
    /// <c>Ft8Decoder.LoadedShimVersion</c> once at startup and pass it here; defaults to 0
    /// for callers (e.g. minimal test fixtures) that do not wire up the native shim.
    /// </param>
    /// <param name="hashTableRejectCountProvider">
    /// Live provider for the native hash-table reject count, surfaced as
    /// <see cref="DaemonStatus.HashTableRejectCount"/> on <c>GET /api/v1/status</c> and the
    /// initial WebSocket <c>status</c> event (f-005-hash-table-saturation-diagnostic, D2).
    /// Unlike <paramref name="shimVersion"/> this value changes over the session, so it is
    /// supplied as a delegate and invoked fresh on each read (callers pass
    /// <c>() =&gt; ft8Decoder.GetHashTableRejectCount()</c>). Defaults to <c>null</c> →
    /// reported as 0 for callers (e.g. minimal test fixtures) that do not wire up the native shim.
    /// </param>
    /// <param name="cycleArchiveDroppedCyclesProvider">
    /// Live provider for the cycle audio archive's dropped-cycle count, surfaced as
    /// <see cref="DaemonStatus.CycleArchiveDroppedCycles"/> on <c>GET /api/v1/status</c> and the
    /// initial WebSocket <c>status</c> event (<c>cycle-audio-archive</c> capability). Changes over
    /// the session like <paramref name="hashTableRejectCountProvider"/>, so it is likewise supplied
    /// as a delegate (callers pass <c>() =&gt; cycleArchiveService.DroppedCycles</c>). Defaults to
    /// <c>null</c> → reported as 0 for callers that do not wire up the archive.
    /// </param>
    /// <param name="captureLossProvider">
    /// Live provider for the capture-loss counters (capture-loss-instrument), surfaced as
    /// <see cref="DaemonStatus.CaptureOverrunCount"/> and
    /// <see cref="DaemonStatus.CaptureChannelDroppedChunks"/> on <c>GET /api/v1/status</c> and the
    /// initial WebSocket <c>status</c> event (callers pass <c>() =&gt; captureManager.GetLossSnapshot()</c>).
    /// Defaults to <c>null</c> → both reported as 0.
    /// </param>
    /// <param name="appScope">
    /// App-instance scope GUID to tag every WebSocket connection accepted through this
    /// instance's <c>/api/v1/ws</c> endpoint (N6). Pass this when a bus that broadcasts
    /// before <see cref="Create"/> runs (e.g. <c>DecodeEventBus</c>, constructed directly in
    /// <c>Program.cs</c> ahead of the web host) must carry the same scope as the sockets this
    /// call will register. Defaults to <c>null</c>, in which case a fresh GUID is minted, as
    /// before.
    /// </param>
    /// <param name="captureHealthMonitor">
    /// Daemon-lifetime capture-health ticker (capture-stall-detection-unattended #188). The
    /// single source of <see cref="DaemonStatus.CaptureActive"/>/<see cref="DaemonStatus.AudioActive"/>/
    /// <see cref="DaemonStatus.DataFlowing"/>/<see cref="DaemonStatus.WatchdogRestartCount"/> on
    /// <c>GET /api/v1/status</c>, the initial WebSocket <c>status</c> event, and every WebSocket
    /// <c>heartbeat</c> frame — construction, starting and stopping are the caller's
    /// responsibility (<c>Program.cs</c>), since its stop must be sequenced inside the same
    /// shutdown guard that protects <paramref name="captureManager"/>'s teardown (design.md
    /// Risk 4). Defaults to <c>null</c> for callers (e.g. minimal test fixtures) that do not
    /// wire up capture health — every surface then reports <see cref="CaptureHealthSnapshot.Empty"/>.
    /// </param>
    /// <param name="captureRecoveryState">
    /// Capture-recovery counters (capture-device-reresolution #187, design.md Decision 5;
    /// FR-072). The single source of <see cref="DaemonStatus.CaptureState"/>/
    /// <see cref="DaemonStatus.CaptureRestartCount"/>/<see cref="DaemonStatus.ConsecutiveCaptureFailures"/>/
    /// <see cref="DaemonStatus.LastCaptureError"/> on <c>GET /api/v1/status</c> and the initial
    /// WebSocket <c>status</c> event. Construction and updates are the caller's responsibility
    /// (<c>Program.cs</c>'s automatic capture-start paths). Defaults to <c>null</c> for callers
    /// that do not wire up capture recovery — every surface then reports <c>"Idle"</c>/all-zero.
    /// </param>
    public static WebApplication Create(
        int port,
        IBindPolicy?                                        bindPolicy                  = null,
        IConfigStore?                                       configStore                 = null,
        IFrequencyStore?                                    frequencyStore              = null,
        IPropModeStore?                                     propModeStore               = null,
        IAdifLogWriter?                                     adifLogWriter               = null,
        IAudioDeviceProvider?                               audioProvider               = null,
        Func<IServiceProvider, IAudioDeviceProvider>?       audioProviderFactory        = null,
        IAudioOutputDeviceProvider?                         audioOutputProvider         = null,
        Func<IServiceProvider, IAudioOutputDeviceProvider>? audioOutputProviderFactory  = null,
        CaptureManager?                                     captureManager              = null,
        DataFlowMonitor?                                    dataFlowMonitor             = null,
        CaptureHealthMonitor?                                captureHealthMonitor        = null,
        CaptureRecoveryState?                                captureRecoveryState        = null,
        ICatState?                                          catState                    = null,
        Action<ILoggingBuilder>?                            configureLogging            = null,
        Action<IServiceCollection>?                         configureServices           = null,
        int                                                  shimVersion                 = 0,
        Func<int>?                                           hashTableRejectCountProvider = null,
        Func<long>?                                          cycleArchiveDroppedCyclesProvider = null,
        Guid?                                                appScope                    = null,
        Func<CaptureLossSnapshot>?                           captureLossProvider         = null)
    {
        // S1: unique scope ID for this WebApp instance, used to tag every WebSocket
        // connection accepted through this app's /api/v1/ws endpoint.  AbortAll(scope)
        // only aborts connections belonging to this instance, preventing test-infrastructure
        // apps (e.g. WebApplicationFactory) from aborting sockets owned by a concurrently
        // running integration-test server.
        //
        // N6: use the caller-supplied value when given — Program.cs generates one up front
        // so DecodeEventBus, constructed before WebApp.Create runs, can carry the same scope
        // as the sockets this call registers — otherwise mint one, as before.
        var scope = appScope ?? Guid.NewGuid();

        // CatEventBus carries scope so BroadcastCatStatus only delivers to sockets
        // belonging to this WebApp instance (scope guard — mirrors AbortAll pattern).
        var catEventBus = new CatEventBus(scope);

        var builder = WebApplication.CreateBuilder();

        // ── Services ──────────────────────────────────────────────────────────

        // Register the scoped CatEventBus before any caller-supplied registrations so
        // that CatPollingService (registered via configureServices) resolves the correct
        // instance when the DI container builds.
        builder.Services.AddSingleton(catEventBus);

        builder.Services.AddSingleton<IBindPolicy>(
            sp => bindPolicy ?? new LoopbackBindPolicy(
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<LoopbackBindPolicy>>()));
        builder.Services.AddSingleton<IAuthPolicy, NullAuthPolicy>();

        builder.Services.AddSingleton<IConfigStore>(
            configStore ?? new InMemoryConfigStore());

        builder.Services.AddSingleton<IFrequencyStore>(
            frequencyStore ?? new InMemoryFrequencyStore());

        builder.Services.AddSingleton<IPropModeStore>(
            propModeStore ?? new InMemoryPropModeStore());

        // Decode-filter store (decode-panel-filtering): always in-memory, never persisted —
        // no test/production override parameter exists because there is only ever one kind
        // of implementation (design.md Decision 3). Registered here, before configureServices
        // runs, so QsoAnswererService/QsoCallerService factories (added via configureServices
        // in Program.cs) can resolve IDecodeFilterStore from the same container.
        builder.Services.AddSingleton<IDecodeFilterStore, DecodeFilterStore>();

        // engagement-target-validation: default pass-through registered here (before
        // configureServices below), so any caller that doesn't wire up
        // ICallsignRegionStore/ICallsignGrammarStore (test fixtures, minimal hosts) still gets a
        // resolvable IEngagementTargetValidator that behaves exactly like today (no rejections) —
        // mirrors the IAuthPolicy/NullAuthPolicy default-then-override pattern below. Daemon's
        // Program.cs overrides this via configureServices with the real, store-backed validator.
        builder.Services.AddSingleton<IEngagementTargetValidator, NullEngagementTargetValidator>();

        // IAdifLogWriter: supplied explicitly by callers that need to capture writes (qso-log-dialog).
        // When null, the endpoint returns 503 (no writer available) — which is the correct behaviour
        // for test instances that do not wire the TX subsystem.
        if (adifLogWriter is not null)
            builder.Services.AddSingleton<IAdifLogWriter>(adifLogWriter);

        if (audioProviderFactory is not null)
            builder.Services.AddSingleton<IAudioDeviceProvider>(audioProviderFactory);
        else
            builder.Services.AddSingleton<IAudioDeviceProvider>(
                audioProvider ?? new InMemoryAudioDeviceProvider());

        if (audioOutputProviderFactory is not null)
            builder.Services.AddSingleton<IAudioOutputDeviceProvider>(audioOutputProviderFactory);
        else
            builder.Services.AddSingleton<IAudioOutputDeviceProvider>(
                audioOutputProvider ?? new InMemoryAudioOutputDeviceProvider());

        // Caller-supplied DI registrations (e.g. LoggingPipeline, LogRotationService).
        configureServices?.Invoke(builder.Services);

        // AOT-safe JSON serialisation.
        builder.Services.ConfigureHttpJsonOptions(opts =>
            opts.SerializerOptions.TypeInfoResolverChain.Insert(0, AppJsonContext.Default));

        // ── Kestrel ───────────────────────────────────────────────────────────

        // Always resolve IBindPolicy from DI so the same instance is used
        // everywhere — Kestrel, the DI container, and future callers all see the
        // same object.  Constructing a second instance inline would cause Kestrel
        // to silently bypass any config-derived state on the registered singleton.
        builder.WebHost.ConfigureKestrel((_, kestrel) =>
        {
            var policy = kestrel.ApplicationServices.GetRequiredService<IBindPolicy>();
            var endpoint = policy.Resolve(IPAddress.Loopback, port);
            kestrel.Listen(endpoint);
        });

        // Logging: use the caller-supplied configuration (FR-019) or fall back to
        // a minimal warning-only setup so tests stay quiet by default.
        if (configureLogging is not null)
            configureLogging(builder.Logging);
        else
            builder.Logging.SetMinimumLevel(LogLevel.Warning);

        var app = builder.Build();

        // ── Middleware ────────────────────────────────────────────────────────

        // Auth middleware (D3): placed before UseWebSockets, UseDefaultFiles,
        // UseStaticFiles, and all route registrations so that every request —
        // including WebSocket upgrades and static-file requests — is gated.
        // AOT-safe: plain lambda, no reflection or attribute-based filters.
        var authPolicy = app.Services.GetRequiredService<IAuthPolicy>();

        // Paths that must be reachable before authentication (browsers cannot
        // carry ?key= into sub-resource requests after the initial page-load):
        //   /login.html  — the auth UI itself
        //   /css/        — stylesheets
        //   /js/         — ES module scripts
        //   /favicon.ico — browser chrome (avoids a spurious 302 in the console)
        // API paths are intentionally excluded — they must always be gated.
        static bool IsPublicPath(PathString path) =>
            path.StartsWithSegments("/login.html",  StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/css",         StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/js",          StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/favicon.ico",             StringComparison.OrdinalIgnoreCase);

        app.Use(async (ctx, next) =>
        {
            if (IsPublicPath(ctx.Request.Path))
            {
                await next(ctx);
                return;
            }

            // SEC-002B: Allow genuine WebSocket upgrade requests to /api/v1/ws through
            // the auth middleware.  Auth for non-loopback WS connections is delegated to
            // the first WS message frame (see the /api/v1/ws handler below and
            // WebSocketHub.AuthenticateViaFrameAsync).
            //
            // IMPORTANT: the path scope (/api/v1/ws) is required.  Without it, any REST
            // request that carries the 'Upgrade: websocket' header would bypass auth
            // entirely (F1 — QA review R1).  Plain HTTP GETs, REST calls, and any
            // other path that happens to carry the header still go through normal
            // credential gating and return 401.
            bool isWebSocketUpgrade =
                ctx.Request.Path.StartsWithSegments("/api/v1/ws", StringComparison.OrdinalIgnoreCase) &&
                ctx.Request.Headers.TryGetValue("Upgrade", out var upgradeValues) &&
                upgradeValues.ToString().Equals("websocket", StringComparison.OrdinalIgnoreCase);

            if (isWebSocketUpgrade)
            {
                await next(ctx);
                return;
            }

            var remoteIp      = ctx.Connection.RemoteIpAddress;
            var apiKeyHeader  = ctx.Request.Headers["X-Api-Key"].ToString();
            var keyQueryParam = ctx.Request.Query["key"].ToString();

            if (!authPolicy.IsAuthorized(
                    remoteIp,
                    apiKeyHeader.Length  > 0 ? apiKeyHeader  : null,
                    keyQueryParam.Length > 0 ? keyQueryParam : null))
            {
                // API paths and WebSocket upgrades return 401 so JS can handle them.
                // Browser page-loads (everything else) redirect to the login page.
                // Note: StartsWithSegments uses segment-boundary comparison; "/api" (no
                // trailing slash) correctly matches /api/v1/status, /api/v1/ws, etc.
                if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return;
                }

                var returnUrl = Uri.EscapeDataString(ctx.Request.Path.Value ?? "/");
                ctx.Response.Redirect($"/login.html?return={returnUrl}");
                return;
            }

            await next(ctx);
        });

        app.UseWebSockets();

        // Static files from the `web/` directory next to the executable.
        var webRoot = Path.Combine(AppContext.BaseDirectory, "web");
        if (Directory.Exists(webRoot))
        {
            var fileProvider = new PhysicalFileProvider(webRoot);

            // Map GET / → /index.html (must precede UseStaticFiles).
            app.UseDefaultFiles(new DefaultFilesOptions
            {
                FileProvider = fileProvider,
                RequestPath  = string.Empty,
            });

            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = fileProvider,
                RequestPath  = string.Empty,
            });
        }

        // Logger for the config POST endpoint (CAT validation warnings).
        var configApiLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                          .CreateLogger("OpenWSFZ.Web.ConfigApi");

        // ── State notices (FR-130) ────────────────────────────────────────────
        // Every configuration change passes through the store, so one subscription covers them all,
        // including the saves the daemon makes by itself.
        var notifierStore  = app.Services.GetRequiredService<IConfigStore>();

        // FR-141: the bind address and the passphrase are read once, at startup. Compared here so
        // neither ever leaves the daemon.
        var startupRemoteAccess = notifierStore.Current.RemoteAccess;
        bool RemoteAccessRestartDue(AppConfig config)
            => config.RemoteAccess.Enabled != startupRemoteAccess.Enabled
               || !string.Equals(config.RemoteAccess.Passphrase ?? "", startupRemoteAccess.Passphrase ?? "",
                                 StringComparison.Ordinal);
        var stateNotifier  = new StateNotifier(
            scope,
            notifierStore.Current,
            () => WebSocketHub.BuildStatusMessage(
                notifierStore, captureHealthMonitor, catState, shimVersion,
                hashTableRejectCountProvider?.Invoke() ?? 0,
                cycleArchiveDroppedCyclesProvider?.Invoke() ?? 0,
                captureLossProvider?.Invoke() ?? default,
                dataFlowMonitor?.LastChunkAgeMs,
                captureRecoveryState,
                notifierStore.Current.AudioDeviceId is not null && notifierStore.Current.DecodingEnabled,
                app.Services.GetService<PttRuntimeInfo>()?.Method,
                RemoteAccessRestartDue(notifierStore.Current)),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("OpenWSFZ.Web.StateNotifier"));
        notifierStore.OnSaved += stateNotifier.ConfigSaved;
        app.Lifetime.ApplicationStopping.Register(() => notifierStore.OnSaved -= stateNotifier.ConfigSaved);

        // Every TX action tells the pages, whatever its outcome: the controller may not publish for a
        // whole slot, the configuration may not change, and a refused engage can already have aborted a QSO.
        app.Use(async (ctx, next) =>
        {
            try
            {
                await next(ctx);
            }
            finally
            {
                if (HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/api/v1/tx"))
                    stateNotifier.Changed();
            }
        });

        // ── REST Endpoints ────────────────────────────────────────────────────

        // capture-device-reresolution #187 (FR-072): shared by all three DaemonStatus construction
        // sites below plus the WebSocket initial status event, so the four capture-recovery fields
        // are derived identically everywhere. "Idle" per design D5's table needs config (a device
        // configured, decoding enabled) alongside captureRecoveryState's own counters and
        // isCapturing — none of which captureRecoveryState holds a reference to itself.
        (string CaptureState, int CaptureRestartCount, int ConsecutiveCaptureFailures, string? LastCaptureError)
            BuildCaptureRecoveryFields(AppConfig config, bool isCapturing)
        {
            var deviceConfiguredAndDecodingEnabled =
                config.AudioDeviceId is not null && config.DecodingEnabled;
            return (
                captureRecoveryState?.DeriveCaptureState(deviceConfiguredAndDecodingEnabled, isCapturing) ?? "Idle",
                captureRecoveryState?.CaptureRestartCount ?? 0,
                captureRecoveryState?.ConsecutiveCaptureFailures ?? 0,
                captureRecoveryState?.LastCaptureError);
        }

        // Rig fields (issue #252, FR-113): captured from the container, null in fixtures that
        // register neither service.
        var rigStateForStatus  = app.Services.GetService<IRigState>();
        var rigLaunchForStatus = app.Services.GetService<IRigctldLaunchState>();

        // FR-137: the PTT method registered at startup; absent in fixtures without a TX subsystem.
        var pttRuntime = app.Services.GetService<PttRuntimeInfo>();

        app.MapGet("/api/v1/status", (IConfigStore store) =>
        {
            var effectiveFreq = ResolveEffectiveFrequency(catState, store.Current);
            var rigFields = RigStatusFields.From(rigStateForStatus, rigLaunchForStatus);
            // capture-stall-detection-unattended #188 (FR-067/068/069): captureHealthSnapshot is
            // the single source for audioActive/dataFlowing/watchdogRestartCount on every
            // surface. lastChunkAgeMs is computed fresh here, at request time, from
            // DataFlowMonitor's own monotonic timestamp — not carried on the snapshot itself
            // (design D2), so it is correct to the millisecond at the moment of this poll.
            var captureHealthSnapshot = captureHealthMonitor?.Current ?? CaptureHealthSnapshot.Empty;
            var isCapturing = captureManager?.IsCapturing ?? false;
            var recovery = BuildCaptureRecoveryFields(store.Current, isCapturing);
            var captureLoss = captureLossProvider?.Invoke() ?? default;
            return TypedResults.Ok(new DaemonStatus(
                State:               "Running",
                Version:             AssemblyVersion.Get(),
                AudioDevice:         store.Current.AudioDeviceFriendlyName ?? store.Current.AudioDeviceId,
                CaptureActive:       isCapturing,
                AudioActive:         captureHealthSnapshot.AudioActive,
                DecodingEnabled:     store.Current.DecodingEnabled,
                DialFrequencyMHz:    effectiveFreq,
                CatConnectionStatus: catState?.Status.ToString() ?? "Disabled",
                ShimVersion:         shimVersion,
                HashTableRejectCount: hashTableRejectCountProvider?.Invoke() ?? 0,
                CycleArchiveDroppedCycles: cycleArchiveDroppedCyclesProvider?.Invoke() ?? 0,
                CaptureOverrunCount: captureLoss.OverrunCount,
                CaptureChannelDroppedChunks: captureLoss.ChannelDroppedChunks,
                DataFlowing:         captureHealthSnapshot.DataFlowing,
                LastChunkAgeMs:      dataFlowMonitor?.LastChunkAgeMs,
                WatchdogRestartCount: captureHealthMonitor?.WatchdogRestartCount ?? 0,
                CaptureState:        recovery.CaptureState,
                CaptureRestartCount: recovery.CaptureRestartCount,
                ConsecutiveCaptureFailures: recovery.ConsecutiveCaptureFailures,
                LastCaptureError:    recovery.LastCaptureError)
            {
                RigRfPowerWatts     = rigFields.RfPowerWatts,
                RigRfPowerFraction  = rigFields.RfPowerFraction,
                RigMode             = rigFields.Mode,
                RigStateAgeMs       = rigFields.StateAgeMs,
                RigctldLaunchState  = rigFields.LaunchState,
                RigctldRestartCount = rigFields.RestartCount,
                TransmitAllowed     = store.Current.Tx?.TransmitAllowed ?? true,
                CatReason           = catState?.Reason,
                CatPttNote          = catState?.PttNote,
                PttMethodRunning    = pttRuntime?.Method,
                RemoteAccessRestartDue = RemoteAccessRestartDue(store.Current),
            });
        });

        app.MapGet("/api/v1/audio/devices", async (
            IAudioDeviceProvider provider,
            CancellationToken ct) =>
        {
            var devices = new List<AudioDeviceInfo>(await provider.GetDevicesAsync(ct));
            return TypedResults.Ok(devices);
        });

        app.MapGet("/api/v1/audio/output-devices", async (
            IAudioOutputDeviceProvider outputProvider,
            CancellationToken ct) =>
        {
            var devices = new List<AudioDeviceInfo>(await outputProvider.GetDevicesAsync(ct));
            return TypedResults.Ok(devices);
        });

        app.MapGet("/api/v1/serial/ports", () =>
        {
            string[] ports;
            try
            {
                ports = System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p).ToArray();
            }
            catch
            {
                ports = [];
            }
            return TypedResults.Ok(ports);
        });

        app.MapGet("/api/v1/config", (IConfigStore store) =>
            TypedResults.Ok(store.Current));

        app.MapPost("/api/v1/config", async (
            HttpRequest  request,
            IConfigStore store,
            CancellationToken ct) =>
        {
            // POST /api/v1/config applies the body as an OVERLAY on the stored config (design D1,
            // GitHub #193): a key the body omits, at any depth, keeps its stored value. The old
            // full-replace semantics made every omitted key come back as its C# default, and this
            // handler patched up individual fields one at a time (ptt, externalReporting.*,
            // cycleAudioArchive) — a list that was missed three times. See ConfigOverlay.
            string rawBody;
            using (var bodyReader = new StreamReader(request.Body))
                rawBody = await bodyReader.ReadToEndAsync(ct);

            AppConfig config;
            JsonObject bodyObject;
            try
            {
                var bodyNode = JsonNode.Parse(rawBody);

                // A literal JSON null body is "missing"; any other non-object (array, number, string)
                // was always a deserialisation error, so it stays "Malformed JSON.".
                if (bodyNode is null)
                    return Results.BadRequest("Missing or empty request body.");
                if (bodyNode is not JsonObject parsedObject)
                    return Results.BadRequest("Malformed JSON.");

                bodyObject = parsedObject;
                config = ConfigOverlay.Apply(store.Current, bodyObject);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                // Results.BadRequest (non-generic) is intentional: mixing TypedResults.BadRequest<string>
                // with TypedResults.Ok<AppConfig> in the same lambda produces a type-unification error
                // (CS1593) because C# cannot infer a common return type across the two IResult
                // implementations. The non-generic Results.* form returns IResult directly, which
                // resolves the inference. TypedResults.Ok on the happy path is preserved for
                // OpenAPI schema generation on the success response.
                //
                // ArgumentException: JsonNode.Parse rejects a duplicate key with it.
                return Results.BadRequest("Malformed JSON.");
            }

            // ── CAT config validation (FR-031, FR-034) ─────────────────────────
            if (config.Cat is { } cat)
            {
                var sanitisedCat = cat;

                // Clamp pollIntervalSeconds to [1, 60].
                if (cat.PollIntervalSeconds < 1 || cat.PollIntervalSeconds > 60)
                {
                    var clamped = Math.Clamp(cat.PollIntervalSeconds, 1, 60);
                    configApiLogger.LogWarning(
                        "CAT: pollIntervalSeconds {Original} out of range [1, 60] — clamped to {Clamped}.",
                        cat.PollIntervalSeconds, clamped);
                    sanitisedCat = sanitisedCat with { PollIntervalSeconds = clamped };
                }

                // Warn on unknown rigModel (daemon handles graceful disable, no 400 here).
                if (cat.RigModel is not ("SerialCat" or "RigCtld"))
                {
                    configApiLogger.LogWarning(
                        "CAT: unrecognised rigModel '{RigModel}' — CAT will be disabled at runtime.",
                        cat.RigModel);
                }

                if (!ReferenceEquals(sanitisedCat, cat))
                    config = config with { Cat = sanitisedCat };
            }

            // ── TX config validation (ft8-qso-answerer-v1) ─────────────────────
            if (config.Tx is { } txIn)
            {
                var sanitisedTx = txIn;

                // WatchdogMinutes < 1 → CancelAfter(TimeSpan.Zero) = immediate cancellation.
                if (txIn.WatchdogMinutes < 1)
                {
                    configApiLogger.LogWarning(
                        "TX: watchdogMinutes {Original} below minimum (1) — clamped to 1.",
                        txIn.WatchdogMinutes);
                    sanitisedTx = sanitisedTx with { WatchdogMinutes = 1 };
                }
                if (txIn.WatchdogMinutes > 60)
                {
                    configApiLogger.LogWarning(
                        "TX: watchdogMinutes {Original} exceeds maximum (60) — clamped to 60.",
                        txIn.WatchdogMinutes);
                    sanitisedTx = sanitisedTx with { WatchdogMinutes = 60 };
                }

                // RetryCount = 0 means unlimited; watchdog is the backstop.
                if (txIn.RetryCount < 0)
                {
                    configApiLogger.LogWarning(
                        "TX: retryCount {Original} below minimum (0) — clamped to 0.",
                        txIn.RetryCount);
                    sanitisedTx = sanitisedTx with { RetryCount = 0 };
                }
                if (txIn.RetryCount > 200)
                {
                    configApiLogger.LogWarning(
                        "TX: retryCount {Original} exceeds maximum (200) — clamped to 200.",
                        txIn.RetryCount);
                    sanitisedTx = sanitisedTx with { RetryCount = 200 };
                }

                if (!ReferenceEquals(sanitisedTx, txIn))
                    config = config with { Tx = sanitisedTx };
            }

            // osdNhardMax migration marker (NHARD40-DEFAULT M2): the marker is SERVER-OWNED. No
            // request body, however constructed, may set or clear it — only JsonConfigStore.Load()'s
            // own migration logic flips it to true. The overlay merge would otherwise let a body carry
            // it, so force it back to whatever is persisted, whether or not the key was sent. A body
            // that sends no "decoder" leaves the stored decoder section untouched (the overlay keeps
            // it); a body that sends one over a stored null gets a marker of true (#199).
            if (config.Decoder is { } decoderForMarker)
            {
                config = config with
                {
                    Decoder = decoderForMarker with
                    {
                        // No stored decoder section: no persisted 60 can ever have existed, so
                        // no migration is pending and the new section's marker is true (#199).
                        Nhard40MigrationApplied = store.Current.Decoder?.Nhard40MigrationApplied ?? true,
                        // OSD-FIX R4 (2026-10-09): same rule for the 40 -> 24 marker; server-owned.
                        Nhard24MigrationApplied = store.Current.Decoder?.Nhard24MigrationApplied ?? true,
                    },
                };
            }

            // ── Decoder config validation (decoder-settings-page) ───────────────
            if (config.Decoder is { } decoderIn)
            {
                var sanitisedDecoder = decoderIn;

                // Clamp kMinScorePass2 to [5, 30].
                if (decoderIn.KMinScorePass2 < 5 || decoderIn.KMinScorePass2 > 30)
                {
                    var clamped = Math.Clamp(decoderIn.KMinScorePass2, 5, 30);
                    configApiLogger.LogWarning(
                        "Decoder: kMinScorePass2 {Original} out of range [5, 30] — clamped to {Clamped}.",
                        decoderIn.KMinScorePass2, clamped);
                    sanitisedDecoder = sanitisedDecoder with { KMinScorePass2 = clamped };
                }

                // Clamp osdCorrThreshold to [0.05, 0.40].
                if (decoderIn.OsdCorrThreshold < 0.05f || decoderIn.OsdCorrThreshold > 0.40f)
                {
                    var clamped = Math.Clamp(decoderIn.OsdCorrThreshold, 0.05f, 0.40f);
                    configApiLogger.LogWarning(
                        "Decoder: osdCorrThreshold {Original} out of range [0.05, 0.40] — clamped to {Clamped}.",
                        decoderIn.OsdCorrThreshold, clamped);
                    sanitisedDecoder = sanitisedDecoder with { OsdCorrThreshold = clamped };
                }

                // Clamp osdNhardMax to [24, 100] (OSD-FIX R4: 24 is the lowest value TEST measured).
                if (decoderIn.OsdNhardMax < 24 || decoderIn.OsdNhardMax > 100)
                {
                    var clamped = Math.Clamp(decoderIn.OsdNhardMax, 24, 100);
                    configApiLogger.LogWarning(
                        "Decoder: osdNhardMax {Original} out of range [24, 100] — clamped to {Clamped}.",
                        decoderIn.OsdNhardMax, clamped);
                    sanitisedDecoder = sanitisedDecoder with { OsdNhardMax = clamped };
                }

                // Operator threads setting: decoder.threads (the lean engine's worker count): 0 is automatic and is kept; any other value outside [1, 16]
                // is clamped with a warning, like the values above (a negative value becomes 1, never automatic). The clamped value is stored.
                if (decoderIn.Threads != DecoderConfig.AutoThreads
                    && (decoderIn.Threads < DecoderConfig.MinThreads || decoderIn.Threads > DecoderConfig.MaxThreads))
                {
                    int clamped = decoderIn.ClampedThreads;
                    configApiLogger.LogWarning(
                        "Decoder: threads {Original} out of range [{Min}, {Max}] — clamped to {Clamped}.",
                        decoderIn.Threads, DecoderConfig.MinThreads, DecoderConfig.MaxThreads, clamped);
                    sanitisedDecoder = sanitisedDecoder with { Threads = clamped };
                }

                if (!ReferenceEquals(sanitisedDecoder, decoderIn))
                    config = config with { Decoder = sanitisedDecoder };
            }

            // ── External reporting config validation (gridtracker-udp-reporting) ────
            // Any target with a port outside 1–65535 is rejected outright (HTTP 400, no
            // partial persistence) — unlike CAT/TX/Decoder above, which clamp with a warning.
            if (config.ExternalReporting is { } extRep)
            {
                foreach (var target in extRep.Targets)
                {
                    if (target.Port is < 1 or > 65535)
                    {
                        return Results.BadRequest(
                            $"externalReporting target '{target.Name}' has port {target.Port}, " +
                            "which is outside the valid range 1-65535.");
                    }
                }

                // external-reporting-single-connection (task 1.3): a follower with no leaderUrl to
                // relay to can never do anything useful — reject outright rather than persist an
                // unreachable-by-construction config (same HTTP 400/no-partial-persistence pattern
                // as the port check above).
                if (string.Equals(extRep.Role, "follower", StringComparison.Ordinal)
                    && string.IsNullOrWhiteSpace(extRep.LeaderUrl))
                {
                    return Results.BadRequest(
                        "externalReporting.role is \"follower\" but leaderUrl is missing or empty — " +
                        "a follower requires a leaderUrl to relay to.");
                }

                // FR-143 (#195): an address without a scheme used to be saved and then stopped the relay.
                // Only when the body sends role or leaderUrl, so a bad value already in the file (treated
                // as not configured by the service) never blocks an unrelated save.
                if (bodyObject["externalReporting"] is JsonObject extBody
                    && (extBody.ContainsKey("leaderUrl") || extBody.ContainsKey("role"))
                    && string.Equals(extRep.Role, "follower", StringComparison.Ordinal)
                    && !LeaderUrl.IsAbsoluteHttp(extRep.LeaderUrl))
                {
                    return Results.BadRequest(
                        "leaderUrl must be an absolute http(s) address, for example http://192.0.2.10:8080");
                }
            }

            // ── Cycle audio archive config validation (design D5) ──────────────────
            // CycleArchiveService.EnforceRetention treats maxSizeMb <= 0 as "keep 0 bytes" and
            // maxAgeHours <= 0 as "everything is older than the cutoff": either deletes the whole
            // archive on the next sweep. A huge maxAgeHours overflows TimeSpan/DateTime and silently
            // disables retention. So an out-of-range value is rejected (400, nothing persisted) rather
            // than clamped: a data-destroying setting must not be quietly rewritten.
            // Only a value the BODY sent is checked. A stored out-of-range value (file-edited) is left
            // alone, so it can never block an unrelated save.
            if (bodyObject["cycleAudioArchive"] is JsonObject archiveBody)
            {
                if (archiveBody.ContainsKey("maxSizeMb")
                    && config.CycleAudioArchive.MaxSizeMb < CycleAudioArchiveConfig.MinMaxSizeMb)
                {
                    return Results.BadRequest(
                        $"cycleAudioArchive.maxSizeMb must be at least {CycleAudioArchiveConfig.MinMaxSizeMb}: " +
                        "0 or a negative size would make the retention sweep delete the whole archive.");
                }
                if (archiveBody.ContainsKey("maxAgeHours")
                    && config.CycleAudioArchive.MaxAgeHours is < CycleAudioArchiveConfig.MinMaxAgeHours
                                                              or > CycleAudioArchiveConfig.MaxMaxAgeHours)
                {
                    return Results.BadRequest(
                        $"cycleAudioArchive.maxAgeHours must be between {CycleAudioArchiveConfig.MinMaxAgeHours} " +
                        $"and {CycleAudioArchiveConfig.MaxMaxAgeHours}: 0 or a negative age would make the " +
                        "retention sweep delete the whole archive, and a larger one overflows the date arithmetic.");
                }
            }

            // ── PSK Reporter locator validation (FR-096) ───────────────────────────
            // Only a locator the BODY sent is checked, so a stored (file-edited) bad value never blocks an unrelated save.
            // Empty is valid (no locator); anything else must be six Maidenhead characters. Nothing is persisted on failure.
            if (bodyObject["pskReporter"] is JsonObject pskBody
                && pskBody.ContainsKey("locator")
                && !PskLocator.IsValidOrEmpty(config.PskReporter?.Locator))
            {
                return Results.BadRequest(
                    "pskReporter.locator must be empty or six Maidenhead characters, for example JO33ed " +
                    "(two letters A-R, two digits, two letters A-X).");
            }

            // ── Remote access config validation (SEC-001 / D-LAN-006) ──────────────
            // The daemon refuses to start when Enabled = true and Passphrase is absent.
            // Reject the save here so the operator cannot commit an unlaunchable config.
            if (config.RemoteAccess is { Enabled: true } &&
                string.IsNullOrWhiteSpace(config.RemoteAccess.Passphrase))
            {
                return Results.BadRequest(
                    "A passphrase is required when remote access is enabled. " +
                    "Enter a passphrase before saving.");
            }

            var configBeforeSave = store.Current;
            await store.SaveAsync(config, ct);

            // Part D: one Information line per successful save naming the dotted paths that changed.
            // Values are printed only for an allowlist of enum/boolean fields (NFR-021/HK-037).
            configApiLogger.LogInformation(
                "Config saved via API: {Changes}",
                ConfigChangeSummary.Describe(configBeforeSave, store.Current));

            return TypedResults.Ok(store.Current);
        });

        // ── Leader-side relay ingestion endpoint (external-reporting-single-connection) ──
        //
        // Capture IExternalReportingRelayTarget from the service container (may be null in tests
        // or when the daemon-side ExternalReportingService isn't wired) — same pattern as
        // qsoController/catTuner above.
        var externalReportingRelayTarget = app.Services.GetService<IExternalReportingRelayTarget>();

        app.MapPost("/api/v1/external-reporting/relay", async (
            HttpRequest request,
            CancellationToken ct) =>
        {
            // Requirement: "Relay endpoint rejects a request from an unconfigured follower" — no
            // datagram is ever sent to any target when this instance isn't an enabled leader.
            if (externalReportingRelayTarget is null || !externalReportingRelayTarget.CanAcceptRelay)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            RelayBatchRequest? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync(
                    request.Body, AppJsonContext.Default.RelayBatchRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (body is null || body.Datagrams is null || body.Datagrams.Count == 0)
                return Results.BadRequest("Missing or empty \"datagrams\" array.");

            byte[][] decoded;
            try
            {
                decoded = new byte[body.Datagrams.Count][];
                for (var i = 0; i < body.Datagrams.Count; i++)
                    decoded[i] = Convert.FromBase64String(body.Datagrams[i].BytesBase64);
            }
            catch (FormatException)
            {
                return Results.BadRequest("Malformed base64 in \"datagrams\".");
            }

            // design.md Decision 2: the leader is a byte-blind forwarder — it never decodes,
            // reinterprets, or re-derives anything from the payload. EnqueueRelayBatch hands the
            // whole ordered array to the same single-consumer dispatch queue the leader's own
            // outbound sends go through (Decision 3), so this batch is never split by another
            // source mid-dispatch.
            externalReportingRelayTarget.EnqueueRelayBatch(body.FollowerInstanceId ?? "", decoded);
            return Results.Ok();
        });

        app.MapPost("/api/v1/decode/start", async (
            IConfigStore store,
            CancellationToken ct) =>
        {
            if (store.Current.AudioDeviceId is null)
                return Results.BadRequest(
                    "No audio device configured. Select a device in Settings before starting decoding.");

            await store.SaveAsync(store.Current with { DecodingEnabled = true }, ct);
            var freqStart = ResolveEffectiveFrequency(catState, store.Current);
            var startSnapshot = captureHealthMonitor?.Current ?? CaptureHealthSnapshot.Empty;
            var startIsCapturing = captureManager?.IsCapturing ?? false;
            var startRecovery = BuildCaptureRecoveryFields(store.Current, startIsCapturing);
            var captureLoss = captureLossProvider?.Invoke() ?? default;
            return TypedResults.Ok(new DaemonStatus(
                State:               "Running",
                Version:             AssemblyVersion.Get(),
                AudioDevice:         store.Current.AudioDeviceFriendlyName ?? store.Current.AudioDeviceId,
                CaptureActive:       startIsCapturing,
                AudioActive:         startSnapshot.AudioActive,
                DecodingEnabled:     store.Current.DecodingEnabled,
                DialFrequencyMHz:    freqStart,
                CatConnectionStatus: catState?.Status.ToString() ?? "Disabled",
                ShimVersion:         shimVersion,
                HashTableRejectCount: hashTableRejectCountProvider?.Invoke() ?? 0,
                CycleArchiveDroppedCycles: cycleArchiveDroppedCyclesProvider?.Invoke() ?? 0,
                CaptureOverrunCount: captureLoss.OverrunCount,
                CaptureChannelDroppedChunks: captureLoss.ChannelDroppedChunks,
                DataFlowing:         startSnapshot.DataFlowing,
                LastChunkAgeMs:      dataFlowMonitor?.LastChunkAgeMs,
                WatchdogRestartCount: captureHealthMonitor?.WatchdogRestartCount ?? 0,
                CaptureState:        startRecovery.CaptureState,
                CaptureRestartCount: startRecovery.CaptureRestartCount,
                ConsecutiveCaptureFailures: startRecovery.ConsecutiveCaptureFailures,
                LastCaptureError:    startRecovery.LastCaptureError)
            {
                TransmitAllowed = store.Current.Tx?.TransmitAllowed ?? true,
                CatReason       = catState?.Reason,
                CatPttNote      = catState?.PttNote,
                PttMethodRunning = pttRuntime?.Method,
                RemoteAccessRestartDue = RemoteAccessRestartDue(store.Current),
            });
        });

        app.MapPost("/api/v1/decode/stop", async (
            IConfigStore store,
            CancellationToken ct) =>
        {
            await store.SaveAsync(store.Current with { DecodingEnabled = false }, ct);
            var freqStop = ResolveEffectiveFrequency(catState, store.Current);
            var stopSnapshot = captureHealthMonitor?.Current ?? CaptureHealthSnapshot.Empty;
            var stopIsCapturing = captureManager?.IsCapturing ?? false;
            var stopRecovery = BuildCaptureRecoveryFields(store.Current, stopIsCapturing);
            var captureLoss = captureLossProvider?.Invoke() ?? default;
            return TypedResults.Ok(new DaemonStatus(
                State:               "Running",
                Version:             AssemblyVersion.Get(),
                AudioDevice:         store.Current.AudioDeviceFriendlyName ?? store.Current.AudioDeviceId,
                CaptureActive:       stopIsCapturing,
                AudioActive:         stopSnapshot.AudioActive,
                DecodingEnabled:     store.Current.DecodingEnabled,
                DialFrequencyMHz:    freqStop,
                CatConnectionStatus: catState?.Status.ToString() ?? "Disabled",
                ShimVersion:         shimVersion,
                HashTableRejectCount: hashTableRejectCountProvider?.Invoke() ?? 0,
                CycleArchiveDroppedCycles: cycleArchiveDroppedCyclesProvider?.Invoke() ?? 0,
                CaptureOverrunCount: captureLoss.OverrunCount,
                CaptureChannelDroppedChunks: captureLoss.ChannelDroppedChunks,
                DataFlowing:         stopSnapshot.DataFlowing,
                LastChunkAgeMs:      dataFlowMonitor?.LastChunkAgeMs,
                WatchdogRestartCount: captureHealthMonitor?.WatchdogRestartCount ?? 0,
                CaptureState:        stopRecovery.CaptureState,
                CaptureRestartCount: stopRecovery.CaptureRestartCount,
                ConsecutiveCaptureFailures: stopRecovery.ConsecutiveCaptureFailures,
                LastCaptureError:    stopRecovery.LastCaptureError)
            {
                TransmitAllowed = store.Current.Tx?.TransmitAllowed ?? true,
                CatReason       = catState?.Reason,
                CatPttNote      = catState?.PttNote,
                PttMethodRunning = pttRuntime?.Method,
                RemoteAccessRestartDue = RemoteAccessRestartDue(store.Current),
            });
        });

        // ── Decode filter endpoints (decode-panel-filtering) ──────────────────
        //
        // GET  /api/v1/decode-filter — returns the current daemon-owned filter state.
        // POST /api/v1/decode-filter — whole-object replace (matches the existing
        //      POST /api/v1/config convention), then broadcasts decodeFilterChanged to every
        //      connected client (including the one that issued the POST) so every open tab's
        //      popup and rendered table update immediately.

        app.MapGet("/api/v1/decode-filter", (IDecodeFilterStore filterStore) =>
            TypedResults.Ok(filterStore.Current));

        // NOISE-HUM (FR-187): the last 240 measured windows from the daemon's memory, oldest first, so a page that connects or reloads shows its trend at once.
        app.MapGet("/api/v1/noise/history", (INoiseHistory history) =>
            TypedResults.Json(history.Snapshot().ToList(), AppJsonContext.Default.ListNoiseLevelRow));

        app.MapPost("/api/v1/decode-filter", async (
            HttpRequest        request,
            IDecodeFilterStore filterStore,
            CancellationToken  ct) =>
        {
            DecodeFilterState? state;
            try
            {
                state = await request.ReadFromJsonAsync(AppJsonContext.Default.DecodeFilterState, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (state is null)
                return Results.BadRequest("Missing or empty request body.");

            filterStore.Set(state);
            WebSocketHub.BroadcastDecodeFilterChanged(scope, state);

            return TypedResults.Ok(filterStore.Current);
        });

        // ── Frequency list endpoints (FR-042) ─────────────────────────────────

        app.MapGet("/api/v1/frequencies", (IFrequencyStore freqStore) =>
            TypedResults.Ok(freqStore.Entries.ToList()));

        app.MapPost("/api/v1/frequencies", async (
            HttpRequest       request,
            IFrequencyStore   freqStore,
            CancellationToken ct) =>
        {
            List<FrequencyEntry>? entries;
            try
            {
                entries = await request.ReadFromJsonAsync(
                    AppJsonContext.Default.ListFrequencyEntry, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON — expected an array of frequency entries.");
            }

            if (entries is null)
                return Results.BadRequest("Missing or empty request body.");

            await freqStore.SaveAsync(entries, ct);
            stateNotifier.Changed();
            return TypedResults.Ok(freqStore.Entries.ToList());
        });

        // ── Propagation mode list endpoints (qso-log-dialog) ─────────────────

        app.MapGet("/api/v1/prop-modes", (IPropModeStore pmStore) =>
            TypedResults.Ok(pmStore.Entries.ToList()));

        app.MapPost("/api/v1/prop-modes", async (
            HttpRequest       request,
            IPropModeStore    pmStore,
            CancellationToken ct) =>
        {
            List<PropModeEntry>? entries;
            try
            {
                entries = await request.ReadFromJsonAsync(
                    AppJsonContext.Default.ListPropModeEntry, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON — expected an array of prop mode entries.");
            }

            if (entries is null)
                return Results.BadRequest("Missing or empty request body.");

            await pmStore.SaveAsync(entries, ct);
            stateNotifier.Changed();
            return TypedResults.Ok(pmStore.Entries.ToList());
        });

        // ── Region data refresh + status + lookup endpoints (region-lookup-data-refresh) ──

        var regionRefreshLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                     .CreateLogger("OpenWSFZ.Web.RegionDataRefreshApi");

        // This-session refresh history, captured by both the refresh endpoint (writer) and the
        // status endpoint (reader) via closure — same pattern as regionRefreshLogger above. No
        // new persistence: resets on daemon restart, consistent with "refresh is never
        // automatic" (f-006 §6.1). Not a static/singleton field — scoped to this WebApp instance
        // like every other captured variable in this method.
        var regionRefreshHasRun    = false;
        DateTimeOffset? regionRefreshLastUtc        = null;
        bool?           regionRefreshLastSucceeded  = null;
        string?         regionRefreshLastVersion    = null;
        string?         regionRefreshLastError      = null;

        app.MapPost("/api/v1/region-data/refresh", async (
            ICountryFileSource    source,
            ICountryFileConverter converter,
            ICallsignRegionStore  regionStore,
            CancellationToken     ct) =>
        {
            string xml;
            try
            {
                xml = await source.FetchAsync(ct);
            }
            catch (CountryFileFetchException ex)
            {
                regionRefreshLogger.LogWarning(ex,
                    "Region data refresh: fetch from country-files.com failed — existing data retained.");
                regionRefreshHasRun          = true;
                regionRefreshLastUtc         = DateTimeOffset.UtcNow;
                regionRefreshLastSucceeded   = false;
                regionRefreshLastError       = ex.Message;
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway, detail: ex.Message);
            }

            IReadOnlyList<CallsignRegionEntry> converted;
            try
            {
                // Pass-through mode (prefixBlocksOnly: false): callsign-regions.json is never
                // committed to version control, so individual-callsign exception entries are
                // installed unfiltered (region-lookup-data-refresh, NFR-021 note in design.md).
                converted = converter.Convert(xml, prefixBlocksOnly: false);
            }
            catch (CountryFileConversionException ex)
            {
                regionRefreshLogger.LogWarning(ex,
                    "Region data refresh: conversion of fetched release failed — existing data retained.");
                regionRefreshHasRun          = true;
                regionRefreshLastUtc         = DateTimeOffset.UtcNow;
                regionRefreshLastSucceeded   = false;
                regionRefreshLastError       = ex.Message;
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway, detail: ex.Message);
            }

            try
            {
                await regionStore.SaveAsync(converted, ct);
                stateNotifier.Changed();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // f-006 §6.2: mirror the fetch/convert siblings above — a write failure (disk
                // full, permissions, AV lock) is logged and reported the same way, rather than
                // propagating as an unhandled 500. SaveAsync is atomic (write-temp-then-rename),
                // so existing region data is guaranteed untouched by a failed write.
                regionRefreshLogger.LogWarning(ex,
                    "Region data refresh: saving converted data failed — existing data retained.");
                regionRefreshHasRun          = true;
                regionRefreshLastUtc         = DateTimeOffset.UtcNow;
                regionRefreshLastSucceeded   = false;
                regionRefreshLastError       = ex.Message;
                return Results.Problem(statusCode: StatusCodes.Status502BadGateway, detail: ex.Message);
            }

            // Best-effort extraction of the release's VERyyyymmdd marker entry (see
            // cty-dat-format's version-tracking convention) so the operator can confirm which
            // release was installed. Absent or unrecognised → null, not a failure.
            var releaseVersion = converted
                .Select(e => e.PrefixStart)
                .FirstOrDefault(alias =>
                    alias.Length == 11 &&
                    alias.StartsWith("VER", StringComparison.Ordinal) &&
                    alias[3..].All(char.IsAsciiDigit))
                ?[3..];

            // regionStore.Entries.Count (not converted.Count): CallsignRegionStore.SaveAsync may
            // silently top up a synthetic Q-series entry the converted release doesn't carry (see
            // its remarks) — report what's actually active after the save, not the pre-save count,
            // so the two numbers can never quietly disagree.
            var activeCount = regionStore.Entries.Count;

            regionRefreshHasRun         = true;
            regionRefreshLastUtc        = DateTimeOffset.UtcNow;
            regionRefreshLastSucceeded  = true;
            regionRefreshLastVersion    = releaseVersion;
            regionRefreshLastError      = null;

            regionRefreshLogger.LogInformation(
                "Region data refresh succeeded: {Count} entries installed (release {Version}).",
                activeCount, releaseVersion ?? "unknown");

            return TypedResults.Ok(new RegionRefreshResponse(true, activeCount, releaseVersion));
        });

        // GET /api/v1/region-data/status (f-006 §6.1): operator-facing summary of the active
        // region table and this session's refresh history — no GUI reachability existed for the
        // refresh capability until this endpoint + the "Region data" settings tab were added.
        // EffectiveSuppressUnknownRegion (decode-noise-suppression, task 3.4) reuses this same
        // entry-count check via DecodeNoiseSuppressionDefaults — the single source of truth also
        // consulted by OpenWSFZ.Daemon's DecodeNoiseSuppressionFilter — so the settings page never
        // computes or duplicates this logic itself.
        app.MapGet("/api/v1/region-data/status", (ICallsignRegionStore regionStore, IConfigStore configStore) =>
            TypedResults.Ok(new RegionDataStatusResponse(
                EntryCount:               regionStore.Entries.Count,
                HasRefreshedThisSession:  regionRefreshHasRun,
                LastRefreshUtc:           regionRefreshLastUtc,
                LastRefreshSucceeded:     regionRefreshLastSucceeded,
                LastReleaseVersion:       regionRefreshLastVersion,
                LastErrorMessage:         regionRefreshLastError,
                EffectiveSuppressUnknownRegion: DecodeNoiseSuppressionDefaults.ResolveEffectiveSuppressUnknownRegion(
                    configStore.Current.DecodeNoiseSuppression.SuppressUnknownRegion, regionStore))));

        // GET /api/v1/psk-reporter/status (FR-095): read-only status line for the Settings page. Counts and a reason code, never a
        // callsign. Built from the same per-window counters as the daemon's "PSK Reporter: N decodes seen" log line. When no source is
        // registered (a host without the upload service) the answer comes from the configuration alone.
        app.MapGet("/api/v1/psk-reporter/status", (IConfigStore configStore, IPskReporterStatusSource? source) =>
            TypedResults.Ok(source?.GetStatus() ?? new PskReporterStatus(
                configStore.Current.PskReporter?.Enabled == true ? PskReporterStates.Waiting : PskReporterStates.Off,
                null, 0, null, new PskReporterWindowCounts(0, 0, 0, 0, 0, 0, 0, 0))));

        // GET /api/v1/region-data/lookup?callsign={token} (f-006 §6.4): read-only diagnostic —
        // resolves a callsign against the active region table using the same longest-prefix-match
        // logic the decode pipeline uses (ICallsignRegionStore.TryGetRegion), so an operator can
        // confirm coverage or investigate an "Unknown" result without decoding a live signal.
        app.MapGet("/api/v1/region-data/lookup", (string? callsign, ICallsignRegionStore regionStore) =>
        {
            if (string.IsNullOrWhiteSpace(callsign))
                return Results.BadRequest("Missing or empty callsign query parameter.");

            var region = regionStore.TryGetRegion(callsign);

            return TypedResults.Ok(region is null
                ? new RegionLookupResponse(false, null, null, null, null, false)
                : new RegionLookupResponse(true, region.Entity, region.Continent, region.CqZone, region.ItuZone, region.Synthetic));
        });

        // ── Tune endpoint (FR-045) ────────────────────────────────────────────

        var tuneLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                     .CreateLogger("OpenWSFZ.Web.TuneApi");

        // Capture ICatTuner from the service container (may be null in tests or when CAT is disabled).
        // Captured here rather than as a handler parameter to avoid the RequestDelegateGenerator
        // mistakenly treating a nullable interface as a JSON-bound body parameter.
        var catTuner = app.Services.GetService<ICatTuner>();

        // Capture ICatController (lifecycle control — retry on demand).
        var catController = app.Services.GetService<ICatController>();

        // Capture IQsoController (may be null in tests or when the TX subsystem is not wired).
        var qsoController = app.Services.GetService<IQsoController>();

        // "TX armed" as the status reports it: the saved auto-answer setting, or a session that is armed without saving it
        // (a Hound engagement, FR-158).
        bool TxArmed(IConfigStore store)
            => (store.Current.Tx?.AutoAnswer ?? false) || qsoController?.SessionArmed == true;

        // Capture IPttController (cat-tx-ptt, task 17.3) — the currently-running singleton
        // resolved by Program.cs's Ptt.Method switch at DI-registration time. May be null in
        // test fixtures that don't wire the TX subsystem; POST /api/v1/ptt/test treats that
        // the same as "nothing to test" (503). A newly-selected ptt.method only takes effect
        // after a daemon restart (remote-daemon-restart: no longer requires physical/console
        // access — see POST /api/v1/system/restart below).
        var pttController = app.Services.GetService<IPttController>();

        // Colour palettes (FR-144): mapped only where the host gave them a folder (the daemon does;
        // most test fixtures do not).
        if (app.Services.GetService<PaletteStore>() is { } palettes)
            PaletteEndpoints.Map(app, palettes, () => _ = WebSocketHub.BroadcastPaletteChanged(scope));

        // Rig set endpoints (issue #252, FR-114).
        RigEndpoints.Map(app, app.Services.GetService<IRigController>(), app.Services.GetService<IRigControlsView>());
        var recentQsos     = app.Services.GetService<RecentQsoRegister>();   // issues #313/#314
        var rigStateForLog = app.Services.GetService<IRigState>();
        var rigLogLogger   = app.Services.GetRequiredService<ILoggerFactory>()
                                         .CreateLogger("OpenWSFZ.Web.RigApi");

        // Capture IDaemonRelauncher (remote-daemon-restart) — the narrow seam
        // POST /api/v1/system/restart spawns a replacement process through. Null in test
        // fixtures that don't register one; the endpoint logs and refuses to proceed rather
        // than throwing, exactly like the pttController/qsoController null-guards above.
        var daemonRelauncher = app.Services.GetService<IDaemonRelauncher>();

        // Capture IQsoRoleSwitcher for runtime role switching (Call CQ, task 11.5).
        // Null in tests that register a plain IQsoController stub rather than the full router.
        var qsoRoleSwitcher = app.Services.GetService<IQsoRoleSwitcher>();

        // Hound mode (FR-154, FR-155). Null where the router is not wired: Hound mode then does not exist.
        var houndMode = app.Services.GetService<IHoundModeController>();

        // Capture AudioOffsetEventBus (may be null in tests that don't register it).
        var audioOffsetEventBus = app.Services.GetService<AudioOffsetEventBus>();

        // Capture IAdifLogWriter (may be null in tests that don't wire the TX subsystem).
        // Using a different local name to avoid shadowing the method parameter of the same name.
        var adifLogSvc = app.Services.GetService<IAdifLogWriter>();

        // Capture ILogFileSource (log-viewer). May be null in tests that don't wire up
        // LoggingPipeline — both endpoints below treat that the same as "no active log file".
        var logFileSource = app.Services.GetService<ILogFileSource>();

        // ── GET /api/v1/logs/tail (log-viewer) ────────────────────────────────
        // Returns the last N lines (default 150, capped at 1000) of the daemon's currently
        // active log file. Returns an empty array with HTTP 200 — never an error — when file
        // logging is disabled or no log file has been created yet.
        const int DefaultTailLines = 150;
        const int MaxTailLines     = 1000;

        app.MapGet("/api/v1/logs/tail", (int? lines) =>
        {
            var requested = Math.Clamp(lines ?? DefaultTailLines, 1, MaxTailLines);
            var path      = logFileSource?.CurrentLogFilePath;

            if (path is null || !File.Exists(path))
                return TypedResults.Ok(new LogTailResponse([]));

            try
            {
                // FileShare.ReadWrite: the Serilog file sink (buffered, same process) may hold
                // the file open for writing concurrently — this read must not be blocked by that.
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                var allLines = sr.ReadToEnd()
                                  .Split('\n')
                                  .Select(l => l.TrimEnd('\r'))
                                  .ToArray();

                var tail = allLines.Length > requested
                    ? allLines[^requested..]
                    : allLines;
                return TypedResults.Ok(new LogTailResponse(tail));
            }
            catch (IOException)
            {
                // Rotation/deletion raced with this read — treat as "nothing to show" rather
                // than surfacing a transient filesystem error to the operator.
                return TypedResults.Ok(new LogTailResponse([]));
            }
        });

        // ── GET /api/v1/logs/full (log-viewer) ────────────────────────────────
        // Returns the complete current contents of the daemon's currently active log file as
        // plain text. Returns an empty body with HTTP 200 when no active log file exists.
        app.MapGet("/api/v1/logs/full", () =>
        {
            var path = logFileSource?.CurrentLogFilePath;

            if (path is null || !File.Exists(path))
                return Results.Text(string.Empty, "text/plain");

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var sr = new StreamReader(fs);
                return Results.Text(sr.ReadToEnd(), "text/plain");
            }
            catch (IOException)
            {
                return Results.Text(string.Empty, "text/plain");
            }
        });

        app.MapPost("/api/v1/tune", async (
            HttpRequest       request,
            IConfigStore      store,
            CancellationToken ct) =>
        {
            TuneRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.TuneRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (body?.FrequencyMHz is not { } freq)
                return Results.BadRequest("Missing or non-numeric frequencyMHz.");

            if (freq < 0)
                return Results.BadRequest("frequencyMHz must not be negative.");

            var status = catState?.Status ?? CatConnectionStatus.Disabled;

            if (status is CatConnectionStatus.Connected or CatConnectionStatus.Connecting)
            {
                // CAT active path: command the rig; ICatTuner updates CatState optimistically.
                if (catTuner is null)
                {
                    tuneLogger.LogWarning(
                        "POST /api/v1/tune: CAT status is {Status} but no ICatTuner is registered.",
                        status);
                    return Results.Problem(
                        statusCode: StatusCodes.Status502BadGateway,
                        detail: "CAT tuner service is not available.");
                }

                try
                {
                    await catTuner.SetDialFrequencyAsync(freq, ct);
                }
                catch (Exception ex)
                {
                    tuneLogger.LogWarning(ex,
                        "POST /api/v1/tune: SetDialFrequencyAsync({FreqMHz}) failed: {Message}",
                        freq, ex.Message);
                    return Results.Problem(
                        statusCode: StatusCodes.Status502BadGateway,
                        detail: "CAT set-frequency command failed.");
                }
            }
            else
            {
                // CAT inactive path: update the manual dial frequency config.
                var updated = store.Current with
                {
                    DecodeLog = (store.Current.DecodeLog ?? new DecodeLogConfig())
                                    with { DialFrequencyMHz = freq }
                };
                await store.SaveAsync(updated, ct);
            }

            return TypedResults.Ok(new TuneResponse(freq));
        });

        // ── CAT retry endpoint (FR-034) ───────────────────────────────────────

        app.MapPost("/api/v1/cat/retry", () =>
        {
            if (catController is null)
                return Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "CAT polling service is not available.");

            catController.TriggerRetry();
            return Results.NoContent();
        });

        // ── PTT test endpoint (cat-tx-ptt, task 17.3, FR-057) ─────────────────
        //
        // Fires a brief (~250 ms), silent (zero-amplitude) software PTT pulse against the
        // currently-running IPttController singleton: assert → tiny silence buffer → release.
        // Pass means the assert/release commands were accepted without throwing — it does NOT
        // mean the rig visibly keyed (IRadioConnection.SetPttAsync defines no read-back; see
        // its own doc comment). The operator must still watch the rig.
        //
        // Safety-critical (design.md Decision 6 amendment): this is a second, independent
        // caller of the same DI singleton QsoAnswererService/QsoCallerService already drive.
        // Layer 1 here rejects with 409 while a real QSO is keying; layer 2 (CatPttController/
        // SerialRtsDtrPttController's own SemaphoreSlim, task 17.2) closes the remaining race
        // for any request that gets past this check just as a real transmission begins.
        const int PttTestSampleRate    = 48_000;
        const int PttTestDurationMs    = 250;
        var       pttTestSilence       = new float[PttTestSampleRate * PttTestDurationMs / 1000];

        app.MapPost("/api/v1/ptt/test", async (IConfigStore store, CancellationToken ct) =>
        {
            // FR-134: before everything else, so the operator gets the same answer whatever the method.
            if (!(store.Current.Tx?.TransmitAllowed ?? true))
                return Results.Json(
                    PttTestResponse.Refused("transmit-off"),
                    AppJsonContext.Default.PttTestResponse,
                    statusCode: StatusCodes.Status409Conflict);

            if (qsoController?.Keying == true)
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    detail: "a QSO is currently transmitting");

            // FR-137: the RUNNING method decides, not the saved one (a change needs a restart).
            var method = pttRuntime?.Method ?? store.Current.Ptt?.Method ?? "AudioVox";
            if (PttRuntimeInfo.NeverKeys(method))
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    detail: "PTT method is AudioVox — OpenWSFZ never asserts PTT itself in this " +
                            "mode (the rig's own VOX keys from audio), so there is nothing to test.");

            if (pttController is null)
                return Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "PTT controller is not available.");

            try
            {
                pttController.LoadAudio(pttTestSilence);
                await pttController.KeyDownAsync(ct).ConfigureAwait(false);
                await pttController.KeyUpAsync(ct).ConfigureAwait(false);
                return TypedResults.Ok(new PttTestResponse("pass"));
            }
            catch (PttRefusedException refused)
            {
                // FR-116, FR-135, FR-139: refused; nothing was transmitted.
                return Results.Json(
                    PttTestResponse.Refused(refused.Reason),
                    AppJsonContext.Default.PttTestResponse,
                    statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex)
            {
                // Expected, handleable outcome (a real CAT/serial failure) — not a server
                // error, so HTTP 200 with an error payload rather than a 500 (task 17.3).
                return TypedResults.Ok(new PttTestResponse("error", ex.Message));
            }
        });

        // ── System restart endpoint (remote-daemon-restart) ──────────────────
        //
        // Restarts the daemon process in place: spawns a fresh instance of itself (same
        // executable/args, tagged --relaunched-from — see IDaemonRelauncher), then gracefully
        // stops the current instance via the existing, unmodified ApplicationStopping shutdown
        // chain so the new instance can bind the listening port. Refuses with 409 while a real
        // QSO is transmitting (design.md Decision 5) — same guard, same message style as
        // /api/v1/ptt/test above. Responds 202 immediately; the actual spawn-then-stop runs on
        // a fire-and-forget delayed task (design.md Decision 3) so the HTTP response has time
        // to flush to the client before the connection is torn down.
        var systemRestartLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                              .CreateLogger("OpenWSFZ.Web.SystemRestartApi");
        const int RestartFlushDelayMs = 500;

        app.MapPost("/api/v1/system/restart", () =>
        {
            if (qsoController?.Keying == true)
                return Results.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    detail: "a QSO is currently transmitting");

            _ = Task.Run(async () =>
            {
                await Task.Delay(RestartFlushDelayMs).ConfigureAwait(false);

                if (daemonRelauncher is null)
                {
                    systemRestartLogger.LogError(
                        "POST /api/v1/system/restart: no IDaemonRelauncher is registered — " +
                        "cannot restart.");
                    return;
                }

                // Spawn-before-stop ordering (design.md Decision 3): only stop the current
                // instance once the replacement has been confirmed to start, so the daemon is
                // never left with zero running instances.
                if (daemonRelauncher.TrySpawnReplacement())
                    app.Lifetime.StopApplication();
            });

            return Results.Accepted(uri: (string?)null, value: new SystemRestartResponse("restarting"));
        });

        // ── Audio offset endpoint ─────────────────────────────────────────────

        app.MapPost("/api/v1/audio-offset", async (
            HttpRequest   request,
            IConfigStore  store,
            CancellationToken ct) =>
        {
            AudioOffsetRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.AudioOffsetRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (body is null)
                return Results.BadRequest("Missing or empty request body.");

            if (body.RxHz < 0 || body.RxHz > 3000)
                return Results.BadRequest($"rxHz {body.RxHz} is out of range [0, 3000].");

            if (body.TxHz < 0 || body.TxHz > 3000)
                return Results.BadRequest($"txHz {body.TxHz} is out of range [0, 3000].");

            var currentTx = store.Current.Tx ?? new TxConfig();
            var updated   = store.Current with
            {
                Tx = currentTx with
                {
                    RxAudioOffsetHz = body.RxHz,
                    TxAudioOffsetHz = body.TxHz,
                    HoldTxFreq      = body.HoldTxFreq,
                }
            };
            await store.SaveAsync(updated, ct);

            audioOffsetEventBus?.Publish(body.RxHz, body.TxHz, body.HoldTxFreq);

            return TypedResults.Ok(new AudioOffsetRequest(body.RxHz, body.TxHz, body.HoldTxFreq));
        });

        // ── TX / QSO answerer endpoints (FR-047) ─────────────────────────────

        app.MapGet("/api/v1/tx/status", (IConfigStore store) =>
        {
            var state                = qsoController?.State   ?? QsoState.Idle;
            var partner              = qsoController?.Partner;
            var autoAnswerEnabled    = TxArmed(store);
            var role                 = qsoController?.Role.ToString().ToLowerInvariant() ?? "answerer";
            var callerPartnerSelect  = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying               = qsoController?.Keying ?? false;
            var lastTxMessage        = qsoController?.LastTxMessage;
            var resendArmedFor       = qsoController?.ResendArmedUtc?.UtcDateTime.ToString("O");
            return TypedResults.Ok(new TxStatusResponse(
                state.ToString(), partner, autoAnswerEnabled, role, callerPartnerSelect, keying, lastTxMessage, resendArmedFor,
                HoundClickStarted: houndMode?.IsClickStarted ?? false));
        });

        app.MapPost("/api/v1/tx/enable", async (IConfigStore store, CancellationToken ct) =>
        {
            var currentTx = store.Current.Tx ?? new TxConfig();
            await store.SaveAsync(store.Current with { Tx = currentTx with { AutoAnswer = true } }, ct);
            var state               = qsoController?.State  ?? QsoState.Idle;
            var partner             = qsoController?.Partner;
            var role                = qsoController?.Role.ToString().ToLowerInvariant() ?? "answerer";
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController?.Keying ?? false;
            var lastTxMessage       = qsoController?.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(state.ToString(), partner, AutoAnswerEnabled: true, Role: role, CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        app.MapPost("/api/v1/tx/disable", async (IConfigStore store, CancellationToken ct) =>
        {
            var currentTx = store.Current.Tx ?? new TxConfig();
            await store.SaveAsync(store.Current with { Tx = currentTx with { AutoAnswer = false } }, ct);
            var state               = qsoController?.State  ?? QsoState.Idle;
            var partner             = qsoController?.Partner;
            var role                = qsoController?.Role.ToString().ToLowerInvariant() ?? "answerer";
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController?.Keying ?? false;
            var lastTxMessage       = qsoController?.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(state.ToString(), partner, AutoAnswerEnabled: TxArmed(store), Role: role, CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/resend-last (#314, FR-125) ────────────────────────────
        //
        // Arms the last transmitted message for the START of the next own slot (never late). The
        // refusals are 409: tx-disabled, transmitting, nothing-to-resend.
        app.MapPost("/api/v1/tx/resend-last", async (CancellationToken ct) =>
        {
            var result = qsoController is null
                ? new QsoResendResult(false, "nothing-to-resend")
                : await qsoController.ResendLastAsync(ct);
            return result.Accepted
                ? Results.Json(
                    new ResendLastResponse(result.Message, result.ArmedForUtc?.UtcDateTime.ToString("O"), null),
                    AppJsonContext.Default.ResendLastResponse)
                : Results.Json(
                    new ResendLastResponse(null, null, result.Reason),
                    AppJsonContext.Default.ResendLastResponse,
                    statusCode: StatusCodes.Status409Conflict);
        });

        app.MapPost("/api/v1/tx/abort", async (IConfigStore store, CancellationToken ct) =>
        {
            if (qsoController is not null)
                await qsoController.AbortAsync(ct);

            // D-TX-UI-001: disarm after abort. Idempotent with the save in
            // SafeAbortToIdleAsync — both write the same value; no conflict.
            var currentTx = store.Current.Tx ?? new TxConfig();
            await store.SaveAsync(store.Current with { Tx = currentTx with { AutoAnswer = false } }, ct);

            var state               = qsoController?.State  ?? QsoState.Idle;
            var partner             = qsoController?.Partner;
            var role                = qsoController?.Role.ToString().ToLowerInvariant() ?? "answerer";
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController?.Keying ?? false;
            var lastTxMessage       = qsoController?.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(state.ToString(), partner, AutoAnswerEnabled: false, Role: role, CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/stop-cq (qso-controller — Call CQ graceful stop) ──
        //
        // Requests a graceful stop: any in-progress TX sample completes normally, then the
        // service returns to Idle. Unlike /abort, this does NOT hardcode
        // AutoAnswerEnabled: false in the response — the service may still be mid-TX at the
        // time of the response, and the frontend does not act on this response directly;
        // it waits for the subsequent txState WebSocket event to reflect the completed stop.

        app.MapPost("/api/v1/tx/stop-cq", async (IConfigStore store, CancellationToken ct) =>
        {
            if (qsoController is null)
                return Results.Problem("TX controller not available.", statusCode: 503);

            await qsoController.GracefulStopAsync(ct);

            var state               = qsoController.State;
            var partner             = qsoController.Partner;
            var autoAnswerEnabled   = TxArmed(store);
            var role                = qsoController.Role.ToString().ToLowerInvariant();
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController.Keying;
            var lastTxMessage       = qsoController.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(
                state.ToString(), partner, autoAnswerEnabled, role, callerPartnerSelect, keying, lastTxMessage));
        });

        // ── POST /api/v1/tx/answer-cq (TX-D01 phase-aware CQ answer) ──────────

        app.MapPost("/api/v1/tx/answer-cq", async (
            HttpRequest   request,
            IConfigStore  store,
            CancellationToken ct) =>
        {
            if (qsoController is null)
                return Results.Problem("TX controller not available.", statusCode: 503);

            if (qsoController.State != QsoState.Idle || houndMode?.IsHoundMode == true)
                return Results.Conflict();   // FR-154: in Hound mode a Fox is picked through engage-decode

            AnswerCqRequest? req;
            try
            {
                req = await request.ReadFromJsonAsync(AppJsonContext.Default.AnswerCqRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (req is null)
                return Results.BadRequest("Missing or empty request body.");

            if (!DateTimeOffset.TryParse(
                    req.CqCycleStartUtc,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out var cqCycleStart))
            {
                return Results.BadRequest("cqCycleStartUtc is not a valid ISO 8601 date-time.");
            }

            await qsoController.AnswerCqAsync(req.Callsign, req.FrequencyHz, cqCycleStart, ct);

            var txState             = qsoController.State;
            var txPartner           = qsoController.Partner;
            var txRole              = qsoController.Role.ToString().ToLowerInvariant();
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController.Keying;
            var lastTxMessage       = qsoController.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(txState.ToString(), txPartner, AutoAnswerEnabled: true, Role: txRole, CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/select-responder (qso-caller, None mode) ─────────

        app.MapPost("/api/v1/tx/select-responder", async (
            HttpRequest       request,
            IConfigStore      store,
            CancellationToken ct) =>
        {
            if (qsoController is null)
                return Results.Problem("TX controller not available.", statusCode: 503);

            // 405 if active role is Answerer — this endpoint is caller-only.
            if (qsoController.Role != OpenWSFZ.Abstractions.QsoRole.Caller)
                return Results.StatusCode(405);

            // 409 if the caller is not in WaitAnswer (proxy: QsoState.WaitReport).
            if (qsoController.State != QsoState.WaitReport)
                return Results.Conflict();

            SelectResponderRequest? req;
            try
            {
                req = await request.ReadFromJsonAsync(AppJsonContext.Default.SelectResponderRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (req is null)
                return Results.BadRequest("Missing or empty request body.");

            if (!DateTimeOffset.TryParse(
                    req.ResponseCycleStartUtc,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out var responseCycleStart))
            {
                return Results.BadRequest("responseCycleStartUtc is not a valid ISO 8601 date-time.");
            }

            await qsoController.SelectResponderAsync(req.Callsign, req.FrequencyHz, responseCycleStart, ct);

            var txState             = qsoController.State;
            var txPartner           = qsoController.Partner;
            var txRole              = qsoController.Role.ToString().ToLowerInvariant();
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController.Keying;
            var lastTxMessage       = qsoController.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(txState.ToString(), txPartner, AutoAnswerEnabled: true, Role: txRole, CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/engage-decode (D-CALLER-012) ─────────────────────────────
        //
        // Atomically aborts any in-progress QSO and engages a new one based on the
        // double-clicked decode row.  Dispatches by message type:
        //
        //   CQ ...                 → AnswerCqAsync   (same as clicking a CQ row)
        //   OURS PARTNER -NN/+NN   → EngageAtAsync(SendReport)   → TxReport
        //   OURS PARTNER R±NN/RRR  → EngageAtAsync(SendRr73)     → Tx73/QsoComplete
        //   OURS PARTNER RR73      → EngageAtAsync(Send73)        → Tx73/QsoComplete
        //   OURS PARTNER 73        → abort only (QSO already done)
        //   Any other pattern      → 422 Unprocessable Entity

        var engageDecodeLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                             .CreateLogger("OpenWSFZ.Web.EngageDecodeApi");

        app.MapPost("/api/v1/tx/engage-decode", async (
            HttpRequest   request,
            IConfigStore  store,
            IEngagementTargetValidator engagementValidator,
            CancellationToken ct) =>
        {
            if (qsoController is null)
                return Results.Problem("TX controller not available.", statusCode: 503);

            EngageDecodeRequest? req;
            try
            {
                req = await request.ReadFromJsonAsync(
                    AppJsonContext.Default.EngageDecodeRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (req is null)
                return Results.BadRequest("Missing or empty request body.");

            if (!DateTimeOffset.TryParse(
                    req.CycleStartUtc,
                    null,
                    System.Globalization.DateTimeStyles.RoundtripKind,
                    out var cycleStart))
            {
                return Results.BadRequest("cycleStartUtc is not a valid ISO 8601 date-time.");
            }

            // ── Hound mode (FR-155): the picked row names the Fox ──────────────────
            // FR-161: also a Fox row picked while Hound mode is off (houndPick): the daemon checks the pick, then switches on.
            if (houndMode is not null && (houndMode.IsHoundMode || req.HoundPick))
            {
                var pick = await houndMode.PickAsync(req.Message, cycleStart, req.Confirm, req.HoundPick, ct).ConfigureAwait(false);
                if (pick.FallThrough)
                {
                    // FR-164 rule M2: an ordinary row during a click-started call ended Hound mode; it goes on as with Hound mode off.
                }
                else
                {
                    if (pick.RequiresConfirmation)
                        return Results.Json(
                            new EngagementRejectedResponse(pick.Reason ?? "Rejected."),
                            AppJsonContext.Default.EngagementRejectedResponse,
                            statusCode: StatusCodes.Status409Conflict);
                    if (!pick.Accepted)
                        return Results.Json(
                            new HoundRefusedResponse(pick.Reason ?? "refused"),
                            AppJsonContext.Default.HoundRefusedResponse,
                            statusCode: StatusCodes.Status409Conflict);

                    return TypedResults.Ok(new TxStatusResponse(
                        qsoController.State.ToString(),
                        qsoController.Partner,
                        AutoAnswerEnabled:   TxArmed(store),
                        Role:                qsoController.Role.ToString().ToLowerInvariant(),
                        CallerPartnerSelect: store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First",
                        Keying:              qsoController.Keying,
                        LastTxMessage:       qsoController.LastTxMessage,
                        HoundClickStarted:   houndMode.IsClickStarted));
                }
            }

            // ── Abort-if-not-Idle helper ───────────────────────────────────────────
            //
            // dev-task 2026-07-17-engagement-target-validation-qa-review-findings (Finding F):
            // this used to run unconditionally as "Step 1", ahead of engagement-target-validation's
            // check below — so a rejected target's prior in-progress QSO was aborted for nothing
            // before the operator even saw the confirmation prompt. Now called only once a target
            // is known Allowed (or explicitly confirmed), immediately before the dispatch that
            // actually consumes the abort. The 73/not-addressed-to-us paths below don't validate a
            // target at all, so they still abort unconditionally, same as before.
            async Task<IResult?> AbortIfNotIdleAsync()
            {
                if (qsoController.State != QsoState.Idle)
                {
                    await qsoController.AbortAsync(ct).ConfigureAwait(false);

                    // SafeAbortToIdleAsync runs on the background service thread; poll until
                    // the state propagates.  2-second deadline is generous: in practice
                    // KeyUpAsync completes in <100 ms.
                    var deadline = DateTimeOffset.UtcNow.AddSeconds(2);
                    while (qsoController.State != QsoState.Idle
                           && DateTimeOffset.UtcNow < deadline)
                    {
                        await Task.Delay(10, ct).ConfigureAwait(false);
                    }

                    if (qsoController.State != QsoState.Idle)
                    {
                        return Results.Problem(
                            "QSO did not abort in time; please retry.",
                            statusCode: 503);
                    }
                }
                return null;
            }

            // ── Parse message and dispatch ────────────────────────────────────────

            var txConfig     = store.Current.Tx ?? new TxConfig();
            var ourCallsign  = txConfig.Callsign ?? string.Empty;
            var ourBase      = ourCallsign.Split('/')[0];    // strip /P, /M suffixes

            var tokens = req.Message.Trim().Split(
                ' ', StringSplitOptions.RemoveEmptyEntries);

            if (tokens.Length < 2)
                return Results.UnprocessableEntity();

            // ── Case A: CQ row ────────────────────────────────────────────────────
            if (tokens[0].Equals("CQ", StringComparison.OrdinalIgnoreCase))
            {
                // CQ PARTNER GRID  →  partner = tokens[1]
                // CQ DX PARTNER    →  partner = tokens[2]
                // CQ modifier PARTNER [GRID]  →  partner = tokens[2]
                var partnerCallsign = tokens.Length >= 4 ? tokens[2] : tokens[1];

                // engagement-target-validation: soft block with explicit operator override
                // (design.md Decision 4) — a human is looking at this specific row. Validated
                // BEFORE any abort (Finding F) — a rejected target must leave a prior in-progress
                // QSO completely untouched.
                var cqValidation = engagementValidator.Validate(partnerCallsign);
                if (!cqValidation.IsAllowed && !req.Confirm)
                {
                    // dev-task 2026-07-17-engagement-target-validation-live-verification-findings
                    // (Finding B): logged so a live rejection is diagnosable from the daemon log
                    // alone — the reason previously only reached the HTTP response body, which
                    // ASP.NET Core's request logging never captures.
                    engageDecodeLogger.LogInformation(
                        "engage-decode: rejecting CQ-row engagement target '{Callsign}' — {Reason}",
                        partnerCallsign, cqValidation.RejectionReason);
                    return Results.Json(
                        new EngagementRejectedResponse(cqValidation.RejectionReason ?? "Rejected."),
                        AppJsonContext.Default.EngagementRejectedResponse,
                        statusCode: StatusCodes.Status409Conflict);
                }

                var abortResult = await AbortIfNotIdleAsync().ConfigureAwait(false);
                if (abortResult is not null)
                    return abortResult;

                await qsoController.AnswerCqAsync(
                    partnerCallsign, req.FrequencyHz, cycleStart, ct).ConfigureAwait(false);
            }

            // ── Case B: Directed message TO us ────────────────────────────────────
            else if (tokens.Length >= 3
                     && (tokens[0].Equals(ourCallsign, StringComparison.OrdinalIgnoreCase)
                         || tokens[0].Equals(ourBase,   StringComparison.OrdinalIgnoreCase)))
            {
                var partner = tokens[1];
                var info    = tokens[2];

                static bool IsPlainSnr(string s) =>
                    s.Length == 3
                    && (s[0] == '+' || s[0] == '-')
                    && char.IsDigit(s[1])
                    && char.IsDigit(s[2]);

                static bool IsRReport(string s) =>
                    s.Length >= 4
                    && s[0] == 'R'
                    && IsPlainSnr(s[1..]);

                static bool IsGridSquare(string s) =>
                    (s.Length == 4 || s.Length == 6)
                    && char.IsLetter(s[0]) && char.IsLetter(s[1])
                    && char.IsDigit(s[2])  && char.IsDigit(s[3])
                    && (s.Length == 4 || (char.IsLetter(s[4]) && char.IsLetter(s[5])));

                if (info.Equals("73", StringComparison.OrdinalIgnoreCase))
                {
                    // QSO already complete — abort only.  Return Idle.  No transmission on this
                    // path — engagement-target-validation does not apply, so no target to validate
                    // before aborting.
                    var abortResult = await AbortIfNotIdleAsync().ConfigureAwait(false);
                    if (abortResult is not null)
                        return abortResult;
                }
                else
                {
                    // Every remaining recognised-payload branch below transmits — validate the
                    // target once, up front (design.md Decision 4: soft block with explicit
                    // operator override, since a human is looking at this specific row), BEFORE any
                    // abort (Finding F) — same rationale as the CQ-row branch above.
                    var directedValidation = engagementValidator.Validate(partner);
                    if (!directedValidation.IsAllowed && !req.Confirm)
                    {
                        // See the CQ-row branch above — same rationale (Finding B).
                        engageDecodeLogger.LogInformation(
                            "engage-decode: rejecting directed-message engagement target '{Callsign}' — {Reason}",
                            partner, directedValidation.RejectionReason);
                        return Results.Json(
                            new EngagementRejectedResponse(directedValidation.RejectionReason ?? "Rejected."),
                            AppJsonContext.Default.EngagementRejectedResponse,
                            statusCode: StatusCodes.Status409Conflict);
                    }

                    var abortResult = await AbortIfNotIdleAsync().ConfigureAwait(false);
                    if (abortResult is not null)
                        return abortResult;

                    if (info.Equals("RR73", StringComparison.OrdinalIgnoreCase))
                    {
                        await qsoController.EngageAtAsync(
                            partner, req.FrequencyHz, cycleStart, EngagePoint.Send73, info, req.Snr, ct)
                            .ConfigureAwait(false);
                    }
                    else if (info.Equals("RRR", StringComparison.OrdinalIgnoreCase) || IsRReport(info))
                    {
                        await qsoController.EngageAtAsync(
                            partner, req.FrequencyHz, cycleStart, EngagePoint.SendRr73, info, req.Snr, ct)
                            .ConfigureAwait(false);
                    }
                    else if (IsPlainSnr(info))
                    {
                        await qsoController.EngageAtAsync(
                            partner, req.FrequencyHz, cycleStart, EngagePoint.SendReport, info, req.Snr, ct)
                            .ConfigureAwait(false);
                    }
                    else if (IsGridSquare(info))
                    {
                        // OURCALL PARTNER GRID: partner is answering our CQ with their grid square.
                        // Semantically equivalent to a plain-SNR first exchange — respond with our report.
                        await qsoController.EngageAtAsync(
                            partner, req.FrequencyHz, cycleStart, EngagePoint.SendReport, info, req.Snr, ct)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        // Unrecognised payload (e.g. CQ or free-text bleed-through). Already
                        // aborted above (this is not a validated-target rejection — the abort here
                        // matches this endpoint's pre-existing behaviour for malformed payloads).
                        return Results.UnprocessableEntity();
                    }
                }
            }

            // ── Case C: Message not addressed to us ───────────────────────────────
            else
            {
                // No target to validate on this path — abort unconditionally, same as before.
                var abortResult = await AbortIfNotIdleAsync().ConfigureAwait(false);
                if (abortResult is not null)
                    return abortResult;

                return Results.UnprocessableEntity();
            }

            // ── Step 3: Return new state ──────────────────────────────────────────
            var state               = qsoController.State;
            var partner_out         = qsoController.Partner;
            var role                = qsoController.Role.ToString().ToLowerInvariant();
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var autoAnswer          = TxArmed(store);
            var keying               = qsoController.Keying;
            var lastTxMessage        = qsoController.LastTxMessage;

            return TypedResults.Ok(new TxStatusResponse(
                state.ToString(),
                partner_out,
                AutoAnswerEnabled: autoAnswer,
                Role:              role,
                CallerPartnerSelect: callerPartnerSelect,
                Keying:            keying,
                LastTxMessage:     lastTxMessage));
        });

        // ── POST /api/v1/tx/call-cq (Call CQ button — runtime role switch) ────

        app.MapPost("/api/v1/tx/call-cq", async (IConfigStore store, CancellationToken ct) =>
        {
            // 503 if TX subsystem is not wired (e.g. minimal test fixture).
            if (qsoController is null)
                return Results.Problem("TX controller not available.", statusCode: 503);

            // 409 if any QSO is already in progress, or in Hound mode (FR-154).
            if (qsoController.State != QsoState.Idle || houndMode?.IsHoundMode == true)
                return Results.Conflict();

            if (qsoRoleSwitcher is not null)
            {
                // Full router path: switches to Caller and arms AutoAnswer atomically.
                await qsoRoleSwitcher.SwitchToCallerAsync(ct);
            }
            else
            {
                // Fallback path: no router wired (test fixtures with plain IQsoController stub).
                // Just set AutoAnswer = true; the role field in the response is always "caller".
                var currentTx = store.Current.Tx ?? new TxConfig();
                await store.SaveAsync(
                    store.Current with { Tx = currentTx with { AutoAnswer = true } }, ct);
            }

            var newState            = qsoController.State;
            var newPartner          = qsoController.Partner;
            var callerPartnerSelect = store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First";
            var keying              = qsoController.Keying;
            var lastTxMessage       = qsoController.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(
                newState.ToString(), newPartner, AutoAnswerEnabled: true, Role: "caller",
                CallerPartnerSelect: callerPartnerSelect, Keying: keying, LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/hound-mode (FR-154) ───────────────────────────────

        app.MapPost("/api/v1/tx/hound-mode", async (
            HttpRequest       request,
            IConfigStore      store,
            CancellationToken ct) =>
        {
            if (houndMode is null || qsoController is null)
                return Results.Problem("Hound mode is not available.", statusCode: 503);

            HoundModeRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.HoundModeRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (body?.Enabled is not { } enabled)
                return Results.BadRequest("enabled must be true or false.");

            if (!await houndMode.SetHoundModeAsync(enabled, ct).ConfigureAwait(false))
                return Results.Problem("The running transmission did not stop in time; please retry.", statusCode: 503);

            return TypedResults.Ok(new TxStatusResponse(
                qsoController.State.ToString(),
                qsoController.Partner,
                AutoAnswerEnabled:   TxArmed(store),
                Role:                qsoController.Role.ToString().ToLowerInvariant(),
                CallerPartnerSelect: store.Current.Tx?.CallerPartnerSelect.ToString() ?? "First",
                Keying:              qsoController.Keying,
                LastTxMessage:       qsoController.LastTxMessage,
                HoundClickStarted:   houndMode.IsClickStarted));
        });

        // ── POST /api/v1/tx/caller-partner-select (FR-PILEUP-001) ────────────

        app.MapPost("/api/v1/tx/caller-partner-select", async (
            HttpRequest  request,
            IConfigStore store,
            CancellationToken ct) =>
        {
            CallerPartnerSelectRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(
                    AppJsonContext.Default.CallerPartnerSelectRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (body is null || (body.Mode != "First" && body.Mode != "None"))
                return Results.BadRequest("mode must be \"First\" or \"None\"");

            var parsedMode = body.Mode == "First"
                ? CallerPartnerSelectMode.First
                : CallerPartnerSelectMode.None;

            var currentTx = store.Current.Tx ?? new TxConfig();
            await store.SaveAsync(
                store.Current with { Tx = currentTx with { CallerPartnerSelect = parsedMode } }, ct);

            var state   = qsoController?.State  ?? QsoState.Idle;
            var partner = qsoController?.Partner;
            var role    = qsoController?.Role.ToString().ToLowerInvariant() ?? "answerer";
            var keying  = qsoController?.Keying ?? false;
            var lastTxMessage = qsoController?.LastTxMessage;
            return TypedResults.Ok(new TxStatusResponse(
                state.ToString(), partner,
                AutoAnswerEnabled: TxArmed(store),
                Role: role,
                CallerPartnerSelect: body.Mode,
                Keying: keying,
                LastTxMessage: lastTxMessage));
        });

        // ── POST /api/v1/tx/log-qso (qso-log-dialog) ─────────────────────────

        app.MapPost("/api/v1/tx/log-qso", async (
            HttpRequest       request,
            IConfigStore      store,
            CancellationToken ct) =>
        {
            LogQsoRequest? req;
            try
            {
                req = await request.ReadFromJsonAsync(AppJsonContext.Default.LogQsoRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }

            if (req is null)
                return Results.BadRequest("Missing or empty request body.");

            if (adifLogSvc is null)
                return Results.Problem("ADIF log writer not available.", statusCode: 503);

            // Parse timestamps.
            if (!DateTime.TryParse(req.StartUtc, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var startUtc))
                return Results.BadRequest("startUtc is not a valid ISO 8601 date-time.");

            if (!DateTime.TryParse(req.EndUtc, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var endUtc))
                return Results.BadRequest("endUtc is not a valid ISO 8601 date-time.");

            // Decision D2 (issue #252, FR-118): an empty power field takes the rig's read-back
            // (whole watts, state at most 5 s old); a typed value always wins.
            var rigNow = rigStateForLog?.CanReport == true ? rigStateForLog.Reading : null;
            var (txPowerText, txPowerFromRig) = TxPowerFallback.Resolve(req.TxPower, rigNow, DateTimeOffset.UtcNow);
            if (txPowerFromRig)
                rigLogLogger.LogInformation(
                    "ADIF TX_PWR taken from the rig read-back at {Utc}: {Watts} W.",
                    DateTimeOffset.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                        System.Globalization.CultureInfo.InvariantCulture),
                    txPowerText);

            // Build QsoRecord from the request body.
            var record = new QsoRecord
            {
                PartnerCallsign  = req.Callsign,
                PartnerGrid      = req.Grid,
                RstSent          = req.RstSent,
                RstRcvd          = req.RstRcvd,
                QsoStartUtc      = startUtc,
                QsoEndUtc        = endUtc,
                OperatorCallsign = req.OperatorCallsign,
                OperatorGrid     = store.Current.Tx?.Grid ?? string.Empty,
                DialFrequencyMHz = req.FreqMHz,
                PartnerName      = req.Name,
                TxPower          = txPowerText,
                Comment          = req.Comment,
                PropMode         = req.PropMode,
                ExchSent         = req.ExchSent,
                ExchRcvd         = req.ExchRcvd,
            };

            // Issue #313 (FR-124): a record of this QSO was already saved within 10 minutes: refuse
            // unless the operator confirmed (the dialog's "Save anyway"); nothing is written on the refusal.
            var recordBand = recentQsos?.BandOf(record.DialFrequencyMHz) ?? "unknown";
            if (recentQsos?.RecentlyLoggedAt(record.PartnerCallsign, recordBand) is { } alreadyLoggedAt)
            {
                if (!req.ConfirmDuplicate)
                    return Results.Json(
                        new LogQsoDuplicateResponse("duplicate", alreadyLoggedAt.UtcDateTime.ToString("O")),
                        AppJsonContext.Default.LogQsoDuplicateResponse,
                        statusCode: StatusCodes.Status409Conflict);
                rigLogLogger.LogInformation(
                    "Log QSO: a duplicate record of {Partner} was confirmed by the operator (first saved at {LoggedAt:HH:mm:ss}Z).",
                    record.PartnerCallsign, alreadyLoggedAt.UtcDateTime);
            }

            // Write ADIF log entry.
            await adifLogSvc.AppendQsoAsync(record);
            recentQsos?.RecordLogged(record.PartnerCallsign, recordBand);
            await WebSocketHub.BroadcastQsoLogged(scope, req.Callsign, req.StartUtc);

            // Update retained fields in config for any field whose retain flag is set.
            var currentTxForRetain = store.Current.Tx ?? new TxConfig();
            var needsSave = req.RetainTxPower || req.RetainComment || req.RetainPropMode;

            if (needsSave)
            {
                var updatedTx = currentTxForRetain with
                {
                    RetainedTxPower  = req.RetainTxPower  ? (req.TxPower  ?? string.Empty) : currentTxForRetain.RetainedTxPower,
                    RetainedComment  = req.RetainComment  ? (req.Comment  ?? string.Empty) : currentTxForRetain.RetainedComment,
                    RetainedPropMode = req.RetainPropMode ? (req.PropMode ?? string.Empty) : currentTxForRetain.RetainedPropMode,
                };
                await store.SaveAsync(store.Current with { Tx = updatedTx }, ct);
            }

            return TypedResults.Ok(new LogQsoResponse(Logged: true));
        });

        // ── WebSocket Endpoint ────────────────────────────────────────────────

        // Create a per-class logger from the DI container after the app is built.
        // captureHealthMonitor is captured from the outer scope (closure); it is null in tests
        // that don't wire up audio capture.
        var wsLogger = app.Services.GetRequiredService<ILoggerFactory>()
                                   .CreateLogger("OpenWSFZ.Web.WebSocketHub");

        // Wire the static broadcast logger used by the fire-and-forget path.
        WebSocketHub.SetBroadcastLogger(wsLogger);

        // capture-stall-detection-unattended #188 (design.md Decision 1): the daemon-lifetime
        // CaptureHealthMonitor — not this method — owns constructing/starting/stopping the
        // singleton AudioWatchdog and the per-window ticker. Its stop must be sequenced inside
        // the same shutdown guard that protects captureManager's teardown (design Risk 4), which
        // only the caller (Program.cs) can do, so ownership lives there; this method only reads
        // the ticker's published snapshot via captureHealthMonitor?.Current.

        // S1: abort only this app instance's WebSocket connections at the start of
        // ApplicationStopping so the browser UI goes dark immediately at Ctrl+C.
        // Registered here (inside Create, before the caller's ApplicationStopping hooks)
        // so it fires first — before the capture pipeline's semaphore wait and teardown.
        // The scope guard ensures that a test-infrastructure app (e.g. WebApplicationFactory)
        // cannot abort sockets owned by a concurrently-running integration-test server.
        app.Lifetime.ApplicationStopping.Register(() => WebSocketHub.AbortAll(scope));

        // Captured once so the WebSocket handler can gate new connections without
        // closing over the WebApplication reference itself.
        var appStopping = app.Lifetime.ApplicationStopping;

        app.MapGet("/api/v1/ws", async (HttpContext ctx, IConfigStore store) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            // S2: reject new WebSocket upgrade requests once shutdown has started.
            // Without this gate, the browser's 1-second reconnect timer can fire
            // while Kestrel is still draining, establishing a new connection that
            // was never covered by AbortAll — holding up process exit indefinitely.
            // A 503 response causes ws.js's exponential back-off to take over, so
            // the browser stops hammering the dying process.
            if (appStopping.IsCancellationRequested)
            {
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();

            // SEC-002B: Authenticate non-loopback connections via the first WS frame.
            // Loopback connections (local browser accessing 127.0.0.1) bypass auth here
            // — they were already trusted by the auth middleware (D1).
            // A null RemoteIpAddress is treated as non-loopback and therefore requires
            // auth (F3 — QA review R1).  Under direct-Kestrel deployment this is
            // unreachable in production but we default to requiring auth rather than
            // granting silent trust for an unknown origin.
            var remoteIp = ctx.Connection.RemoteIpAddress;
            if (remoteIp is null || !IPAddress.IsLoopback(remoteIp))
            {
                if (!await WebSocketHub.AuthenticateViaFrameAsync(ws, authPolicy, ctx.RequestAborted))
                    return; // Socket already closed with code 4001 by AuthenticateViaFrameAsync.
            }

            await WebSocketHub.HandleAsync(
                ws, store, captureHealthMonitor, catState,
                wsLogger, scope, shimVersion,
                hashTableRejectCountProvider?.Invoke() ?? 0,
                cycleArchiveDroppedCyclesProvider?.Invoke() ?? 0,
                captureLossProvider?.Invoke() ?? default,
                dataFlowMonitor?.LastChunkAgeMs,
                captureRecoveryState,
                store.Current.AudioDeviceId is not null && store.Current.DecodingEnabled,
                ctx.RequestAborted);
        });

        return app;
    }

    /// <summary>
    /// Resolves the effective dial frequency using the three-tier rule (FR-039):
    ///   1. Live in-session CAT value (<see cref="ICatState.DialFrequencyMHz"/> — non-null)
    ///   2. Persisted last-known CAT value (<see cref="CatConfig.LastPolledFrequencyMHz"/>),
    ///      only when <c>cat.enabled</c> is <c>true</c>
    ///   3. Operator's manual fallback (<see cref="DecodeLogConfig.DialFrequencyMHz"/>)
    /// </summary>
    public static double ResolveEffectiveFrequency(ICatState? catState, AppConfig config)
    {
        if (catState?.DialFrequencyMHz is { } live)
            return live;

        var cat = config.Cat;
        if (cat is { Enabled: true, LastPolledFrequencyMHz: { } persisted })
            return persisted;

        return config.DecodeLog?.DialFrequencyMHz ?? 0.0;
    }
}

/// <summary>
/// In-memory <see cref="IConfigStore"/> used as the default in tests and when
/// no persistent store is supplied to <see cref="WebApp.Create"/>.
/// </summary>
internal sealed class InMemoryConfigStore : IConfigStore
{
    private volatile AppConfig _current;

    public InMemoryConfigStore(AppConfig? initial = null)
        => _current = initial ?? new AppConfig();

    public AppConfig Current => _current;

    public event Action<AppConfig>? OnSaved;

    public void ForceCurrentInMemory(AppConfig config) => _current = config;

    public Task SaveAsync(AppConfig config, CancellationToken ct = default)
    {
        _current = config;
        OnSaved?.Invoke(config);
        return Task.CompletedTask;
    }
}

/// <summary>
/// In-memory <see cref="IAudioDeviceProvider"/> that always returns an empty list.
/// Used as the default in tests.
/// </summary>
internal sealed class InMemoryAudioDeviceProvider : IAudioDeviceProvider
{
    private readonly IReadOnlyList<AudioDeviceInfo> _devices;

    public InMemoryAudioDeviceProvider(IReadOnlyList<AudioDeviceInfo>? devices = null)
        => _devices = devices ?? [];

    public Task<IReadOnlyList<AudioDeviceInfo>> GetDevicesAsync(CancellationToken ct = default)
        => Task.FromResult(_devices);
}

/// <summary>
/// In-memory <see cref="IAudioOutputDeviceProvider"/> that always returns an empty list.
/// Used as the default in tests.
/// </summary>
internal sealed class InMemoryAudioOutputDeviceProvider : IAudioOutputDeviceProvider
{
    private readonly IReadOnlyList<AudioDeviceInfo> _devices;

    public InMemoryAudioOutputDeviceProvider(IReadOnlyList<AudioDeviceInfo>? devices = null)
        => _devices = devices ?? [];

    public Task<IReadOnlyList<AudioDeviceInfo>> GetDevicesAsync(CancellationToken ct = default)
        => Task.FromResult(_devices);
}

/// <summary>
/// In-memory <see cref="IFrequencyStore"/> used as the default in tests and when
/// no persistent store is supplied to <see cref="WebApp.Create"/>.
/// </summary>
internal sealed class InMemoryFrequencyStore : IFrequencyStore
{
    private volatile IReadOnlyList<FrequencyEntry> _entries;

    public InMemoryFrequencyStore(IReadOnlyList<FrequencyEntry>? initial = null)
        => _entries = initial ?? [];

    public IReadOnlyList<FrequencyEntry> Entries => _entries;

    public Task SaveAsync(IReadOnlyList<FrequencyEntry> entries, CancellationToken ct = default)
    {
        _entries = entries;
        return Task.CompletedTask;
    }
}

internal sealed class InMemoryPropModeStore : IPropModeStore
{
    private volatile IReadOnlyList<PropModeEntry> _entries;

    public InMemoryPropModeStore(IReadOnlyList<PropModeEntry>? initial = null)
        => _entries = initial ?? [];

    public IReadOnlyList<PropModeEntry> Entries => _entries;

    public Task SaveAsync(IEnumerable<PropModeEntry> entries, CancellationToken ct = default)
    {
        _entries = entries.ToList();
        return Task.CompletedTask;
    }
}

/// <summary>
/// In-memory <see cref="IDecodeFilterStore"/> — the only implementation this app ever uses
/// (<c>decode-panel-filtering</c> capability, design.md Decision 3): there is no persisted
/// variant, unlike <see cref="IConfigStore"/>/<see cref="IFrequencyStore"/>, because the filter
/// is explicitly never written to disk and always resets to
/// <see cref="DecodeFilterState.Unfiltered"/> on daemon restart.
/// </summary>
internal sealed class DecodeFilterStore : IDecodeFilterStore
{
    // ── fix-decode-filter-new-value-admission, design.md Decision 2/3 ──────────
    // Daemon-side "seen this session" tracking, independent of any connected browser tab
    // (mirrors web/js/main.js's seenEntities/seenContinents/seenCqZones/seenItuZones, but
    // authoritative). Guards both _current and the four seen-sets under one lock so Set and
    // AdmitNewValues never race each other (Decision 3).
    private readonly object _lock = new();
    private readonly HashSet<string> _seenEntities   = new();
    private readonly HashSet<string> _seenContinents = new();
    private readonly HashSet<int>    _seenCqZones    = new();
    private readonly HashSet<int>    _seenItuZones   = new();

    private volatile DecodeFilterState _current = DecodeFilterState.Unfiltered;

    public DecodeFilterState Current => _current;

    public void Set(DecodeFilterState state)
    {
        lock (_lock)
            _current = state;
    }

    public DecodeFilterState? AdmitNewValues(DecodeResult decode)
    {
        var region = decode.Region;
        if (region is null)
            return null;

        lock (_lock)
        {
            var state    = _current;
            var changed  = false;

            var allowedEntities = AdmitOne(region.Entity, _seenEntities, state.AllowedEntities, ref changed);
            var allowedContinents = region.Continent is { } continent
                ? AdmitOne(continent, _seenContinents, state.AllowedContinents, ref changed)
                : state.AllowedContinents;
            var allowedCqZones = region.CqZone is { } cqZone
                ? AdmitOne(cqZone, _seenCqZones, state.AllowedCqZones, ref changed)
                : state.AllowedCqZones;
            var allowedItuZones = region.ItuZone is { } ituZone
                ? AdmitOne(ituZone, _seenItuZones, state.AllowedItuZones, ref changed)
                : state.AllowedItuZones;

            if (!changed)
                return null;

            var updated = state with
            {
                AllowedEntities   = allowedEntities,
                AllowedContinents = allowedContinents,
                AllowedCqZones    = allowedCqZones,
                AllowedItuZones   = allowedItuZones,
            };
            _current = updated;
            return updated;
        }
    }

    /// <summary>
    /// Records <paramref name="value"/> as seen on one axis and, if the axis is currently
    /// narrowed-but-non-empty and the value is newly seen, admits it into a **new**
    /// <see cref="HashSet{T}"/> (copy-on-write — design.md Decision 3, never mutates
    /// <paramref name="currentAllowList"/> in place, which may be read concurrently by
    /// <c>DecodeFilterEvaluator.IsVisible</c> off another thread). Must be called under
    /// <see cref="_lock"/>.
    /// </summary>
    private static HashSet<T>? AdmitOne<T>(
        T value, HashSet<T> seen, HashSet<T>? currentAllowList, ref bool changed) where T : notnull
    {
        var alreadySeen = !seen.Add(value);
        if (alreadySeen)
            return currentAllowList;

        // Never admit into a null (unrestricted) axis — no-op, matches existing default.
        // Never admit into an explicitly empty axis — Decision 5, "Select None" stays absolute.
        if (currentAllowList is null || currentAllowList.Count == 0)
            return currentAllowList;

        var updated = new HashSet<T>(currentAllowList) { value };
        changed = true;
        return updated;
    }
}
