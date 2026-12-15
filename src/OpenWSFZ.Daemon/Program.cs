using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Audio;
using OpenWSFZ.Config;
using OpenWSFZ.Daemon;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.Daemon.Logging;
using OpenWSFZ.Daemon.Rigctld;
using OpenWSFZ.Ft8;
using OpenWSFZ.Ft8.Dsp;
using OpenWSFZ.Web;
using Serilog;
#if WASAPI_SUPPORTED
using System.Runtime.Versioning;
#endif

// Parse CLI options before building the host.
var options = LaunchOptions.Parse(args);

// daemon-background-mode (task 4.1): a background worker detaches from its inherited
// console/controlling terminal before any other startup work — config load, logging pipeline
// construction, host building — per design.md Decision 1. This must run before the
// Console.Error line immediately below, since on Windows that line would otherwise be the
// very thing that fails once FreeConsole() has run (design.md Decision 6).
if (options.IsBackgroundWorker)
    ConsoleDetacher.Detach();

// Resolve the config file path (CLI flag → env var → platform default).
var (configPath, configSource) = ConfigPathResolver.Resolve(options.ConfigPath);
// daemon-background-mode (task 4.2, design.md Decision 6): ConfigPathAnnouncer itself skips
// this direct Console.Error write for a background worker (already detached from its console
// above) — see its doc comment for why that's safe.
ConfigPathAnnouncer.Announce(configSource, configPath, options.IsBackgroundWorker);

// Load (or create) the config file.
// Note: constructed before the logger exists (bootstrap phase).
var configStore = new JsonConfigStore(configPath);

// daemon-background-mode (task 5.1, defect fix): an ordinary interactive cold start
// requesting detachment (--background present, --background-worker/--relaunched-from both
// absent) — spawn a detached --background-worker replacement, confirm it started, then return
// immediately without doing any of the real startup work below (audio capture, decode
// pipeline, web host, AND — crucially — the logging pipeline bootstrap further down); the
// spawned replacement does all of that instead.
//
// This branch must run BEFORE "── Logging setup ──" below, not after: the orchestrator
// (this short-lived --background invocation) has nothing worth logging to a file and exits
// within a couple of seconds — placing it after logging setup (as originally implemented)
// meant every --background invocation created its own throwaway log file via
// loggingPipeline.Apply(), wrote exactly three lines to it, then abandoned it forever the
// moment this branch returned, orphaning a permanently-stopped file in the log directory on
// every single invocation (reported by the Captain during the manual acceptance gate — see
// e.g. openswfz-20260716T152335Z.log/openswfz-20260716T152603Z.log, both 3-line orchestrator
// artifacts, versus openswfz-20260716T152501Z.log, the actual --background-worker child's own
// log, which was always logging correctly). JsonConfigStore's constructor loads Current
// synchronously (see its doc comment), so configStore.Current.Port/.Logging are already valid
// here with no async load required.
if (options.Background && !options.IsBackgroundWorker && options.RelaunchedFromPid is null)
{
    var coldStartPort = options.Port ?? configStore.Current.Port;

    var processPath = Environment.ProcessPath;
    if (processPath is null)
    {
        Console.Error.WriteLine(
            "[OpenWSFZ] --background: cannot spawn a detached replacement — " +
            "Environment.ProcessPath is null.");
        return 1;
    }

    // IL3000: same rationale as DaemonRelauncher.TrySpawnReplacement — only consulted on the
    // dotnet-muxer branch of DaemonRelaunch.ResolveCommand, which can never be true for a
    // process that is itself the AOT-compiled single-file executable.
#pragma warning disable IL3000
    var entryAssemblyLocation = System.Reflection.Assembly.GetEntryAssembly()?.Location ?? string.Empty;
#pragma warning restore IL3000

    var relaunchCmd = DaemonRelaunch.ResolveCommand(
        processPath, args, entryAssemblyLocation, Environment.ProcessId,
        propagateBackgroundWorker: true);

    var coldStartLogDirectory = (configStore.Current.Logging ?? new LoggingConfig()).Directory;

    var result = await BackgroundColdStart.SpawnAndConfirmAsync(
        relaunchCmd.FileName, relaunchCmd.Arguments, coldStartPort, coldStartLogDirectory);

    if (result.SpawnSucceeded)
        Console.Out.WriteLine($"[OpenWSFZ] {result.Message}");
    else
        Console.Error.WriteLine($"[OpenWSFZ] {result.Message}");

    return result.ExitCode;
}

// Resolve the frequencies.json path — same data directory as app.json (FR-042).
var frequenciesPath = Path.Combine(
    Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory,
    "frequencies.json");

// Create the FrequencyStore (logger not available yet; assigned after host builds).
var frequencyStore = new FrequencyStore(frequenciesPath);

// Resolve the prop-modes.json path — same data directory as app.json (qso-log-dialog).
var propModesPath = Path.Combine(
    Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory,
    "prop-modes.json");

// Create the PropModeStore (logger not available yet; assigned after host builds).
var propModeStore = new PropModeStore(propModesPath);

// Resolve the callsign-grammar.json / callsign-regions.json paths — same data
// directory as app.json (f-002-callsign-structure-region-lookup).
var callsignGrammarPath = Path.Combine(
    Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory,
    "callsign-grammar.json");
var callsignRegionsPath = Path.Combine(
    Path.GetDirectoryName(configPath) ?? AppContext.BaseDirectory,
    "callsign-regions.json");

// Create the callsign grammar/region stores (logger not available yet; assigned after host builds).
var callsignGrammarStore = new CallsignGrammarStore(callsignGrammarPath);
var callsignRegionStore  = new CallsignRegionStore(callsignRegionsPath);

// ── Logging setup (FR-019, FR-022, FR-023, FR-024) ────────────────────────────
// Parse the configured log level.  Invalid values fall back to Information.
var logLevel = Enum.TryParse<LogLevel>(configStore.Current.LogLevel, ignoreCase: true, out var parsedLevel)
    ? parsedLevel
    : LogLevel.Information;

// Suppress ASP.NET Core / System framework categories at Warning or higher
// (whichever is more restrictive) so they don't pollute the operator log.
var frameworkLevel = logLevel > LogLevel.Warning ? logLevel : LogLevel.Warning;

// daemon-background-mode (task 7.2, design.md Decision 4): a background worker must guarantee
// file logging is active regardless of the persisted logging.fileEnabled value — forced on in
// memory only for this process; config.json itself is never rewritten (BackgroundLoggingOverride
// returns a distinct in-memory record — see its doc comment), so a subsequent normal
// (non-background) start reverts to exactly whatever was there before.
var loggingOverride = BackgroundLoggingOverride.Resolve(
    configStore.Current.Logging ?? new LoggingConfig(), options.IsBackgroundWorker);

// Bootstrap the Serilog pipeline before any loggerFactory is created so that
// CaptureManager / CycleFramer / Ft8Decoder startup logs reach the file sink.
// daemon-background-mode (task 7.1): suppressConsoleSink is true for a background worker —
// ConsoleDetacher.Detach() has already run by this point (task 4.1), so Console.Out/Error may
// already point at invalid handles (Windows); the console sink is skipped entirely rather than
// configured and left to fail against them.
var loggingPipeline = new LoggingPipeline();
loggingPipeline.Apply(
    loggingOverride.EffectiveConfig, consoleLevel: logLevel,
    suppressConsoleSink: options.IsBackgroundWorker);

// daemon-background-mode (task 7.2): logged once, immediately after the pipeline above installs
// the (now guaranteed-active) file sink, naming the resolved log file path — the one-time
// notice the operator would otherwise have no way to discover, since logging.fileEnabled was
// false in their saved config.
if (loggingOverride.ForcedFileLoggingOn)
    Log.Warning(
        "daemon-background-mode: logging.fileEnabled was false in the persisted configuration — " +
        "forced on in memory for this background-worker process only (config.json is " +
        "unchanged). Log file: {LogFilePath}",
        loggingPipeline.CurrentLogFilePath);

// Standalone logger factory delegates to Log.Logger (set above).
// Pass null so the factory resolves Log.Logger dynamically at each emit, rather than
// capturing the instance at construction time.  This allows loggingPipeline.Apply()
// to replace Log.Logger at runtime (e.g. when the operator enables file logging via
// the settings page) and have all ILogger<T> consumers immediately route to the new
// pipeline — without a daemon restart.
using var loggerFactory = new Serilog.Extensions.Logging.SerilogLoggerFactory(
    null, dispose: false);

void ConfigureLogging(ILoggingBuilder lb)
{
    lb.ClearProviders();
    // Pass no logger so the Serilog MEL provider resolves Log.Logger dynamically
    // at each emit.  This mirrors the standalone loggerFactory above and ensures
    // loggingPipeline.Apply() replacements are visible to all ILogger<T> consumers
    // without a restart.  Note: SetMinimumLevel is still fixed at startup, so
    // console log-level changes still require a restart; file-sink enable/disable
    // and file log level take effect immediately.
    lb.AddSerilog(dispose: false);
    lb.SetMinimumLevel(logLevel);
    lb.AddFilter("Microsoft", frameworkLevel);
    lb.AddFilter("System",    frameworkLevel);
}

// Log the startup info that the bootstrap Console.Error already printed.
var startupLogger = loggerFactory.CreateLogger("OpenWSFZ.Daemon.Program");
startupLogger.LogInformation("Config: {Source} → {Path}", configSource, configPath);
startupLogger.LogInformation("Log level: {Level}", logLevel);

// CLI --port wins; fall back to the persisted config value.
// (The --background cold-start branch above already computed its own copy of this — options
// and configStore are both immutable/already-loaded by that point — before logging existed.)
var port = options.Port ?? configStore.Current.Port;

// region-lookup-data-refresh (f-006): fetch/convert components for the operator-triggered
// POST /api/v1/region-data/refresh endpoint. The HttpClient is long-lived (one instance for the
// daemon's lifetime, matching the style of other singletons constructed here) with a bounded
// timeout so an unreachable country-files.com cannot hang the endpoint indefinitely. The fetch
// only ever happens in response to an explicit operator request (never on startup or a timer).
var countryFileHttpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
countryFileHttpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
    $"OpenWSFZ/{OpenWSFZ.Web.AssemblyVersion.Get()}");
var countryFileSource    = new HttpCountryFileSource(
    countryFileHttpClient, loggerFactory.CreateLogger<HttpCountryFileSource>());
var countryFileConverter = new CountryFilePlistConverter();

// ── Audio capture ─────────────────────────────────────────────────────────────

var audioSource    = new PlatformAudioSource(loggerFactory);
var captureManager = new CaptureManager(audioSource, loggerFactory.CreateLogger<CaptureManager>());

// ── Audio activity monitor (FR-020) ──────────────────────────────────────────

var audioMonitor    = new AudioActivityMonitor();
var dataFlowMonitor = new DataFlowMonitor();

// ── Capture device re-resolution (capture-device-reresolution #187) ──────────
//
// A provider dedicated to the automatic-start paths' own device enumeration (design.md
// Decision 1: "enumerate once per automatic attempt, immediately before it"). Deliberately a
// separate instance from the one WebApp.Create registers for GET /api/v1/audio/devices — both
// are thin wrappers with no persistent per-instance cost (StaThread.Run spins up a fresh
// short-lived thread per call, not per instance), so there is no real duplication cost, and
// keeping them separate means this resolver-only wiring never risks the HTTP endpoint's own
// existing DI registration.
var captureDeviceProvider = new PlatformAudioDeviceProvider(loggerFactory);
var captureRecoveryState  = new CaptureRecoveryState();

var appScope = Guid.NewGuid();

// ── Spectrum analyser ─────────────────────────────────────────────────────
var spectrumAnalyser = new SpectrumAnalyser();
var spectrumBus      = new SpectrumEventBus(appScope);

// Wire monitors and spectrum analyser to the capture callback.
// audioMonitor tracks amplitude for the heartbeat UI (FR-020).
// dataFlowMonitor tracks any-chunk-received for the watchdog (B18).
// spectrumAnalyser accumulates samples and fires SpectrumReady every 2048 samples.
captureManager.ChunkReceived = chunk =>
{
    audioMonitor.ObserveSamples(chunk);
    dataFlowMonitor.OnChunkReceived();
    spectrumAnalyser.Push(chunk);

    // capture-device-reresolution #187 (design.md Decision 4): the consecutive-failure count
    // resets the moment a restarted session delivers its first chunk. Calling this on every
    // chunk (not just detectably-the-first) is equivalent and simpler — see
    // CaptureRecoveryState.RecordChunkReceived's own remarks. Only logs (recovery Warning,
    // design D6) when a failure streak genuinely just ended; a null result (the overwhelming
    // common case) is silent.
    var recovery = captureRecoveryState.RecordChunkReceived();
    if (recovery is not null)
        startupLogger.LogWarning(
            "Capture recovered after {Attempts} automatic attempt(s), {Seconds:F1} s without audio.",
            recovery.Attempts, recovery.Downtime.TotalSeconds);
};

spectrumAnalyser.SpectrumReady += magnitudes =>
{
    // Gate: skip serialisation if no clients are connected.
    if (!spectrumBus.HasClients) return;

    // Map dBFS [−100, −20] → int [0, 255]. (D1)
    // FT8 signals at typical SDR/microphone levels sit at roughly −70 to −85 dBFS per
    // FFT bin. The old [−120, 0] range mapped them to intensities 64–106, visually
    // indistinguishable from the noise floor at ≈64 (uniform blue-cyan wash).
    // Narrowing to [−100, −20] places those signals at intensities 125–188 — clearly
    // distinct from a noise floor at 0 and from clipping at 255.
    const float DbMin   = -100f;
    const float DbMax   =  -20f;
    const float DbRange = DbMax - DbMin; // 80 dB
    var bins = new int[SpectrumAnalyser.OutputBinCount];
    for (var i = 0; i < bins.Length; i++)
    {
        var db = magnitudes[i];
        if (db < DbMin) db = DbMin;
        if (db > DbMax) db = DbMax;
        bins[i] = (int)MathF.Round((db - DbMin) / DbRange * 255f);
    }

    spectrumBus.Publish(bins);
};

// ── CAT rig control (FR-031, FR-032) ─────────────────────────────────────────

// CatState is the live telemetry singleton (task 11.1).
// CatEventBus is constructed inside WebApp.Create (with the app-instance scope)
// and registered in DI — no manual construction needed here.
var catState = new CatState();

// Worked-before index (qso-confirmation): resolves "worked before" advisory state from
// ADIF.log's history, resolving each logged callsign's DXCC entity/continent via the
// callsign region store above. Constructed here (after loggerFactory exists) so it gets a
// real logger, unlike callsignRegionStore/callsignGrammarStore above.
var workedBeforeIndex = new WorkedBeforeIndex(
    configStore, callsignRegionStore, loggerFactory.CreateLogger<WorkedBeforeIndex>());

// ── FT8 decode pipeline ──────────────────────────────────────────────────────

var clock          = new SystemClock();
var ft8Decoder     = new Ft8Decoder(
    clock,
    loggerFactory.CreateLogger<Ft8Decoder>(),
    grammarStore:      callsignGrammarStore,
    regionStore:       callsignRegionStore,
    workedBeforeIndex: workedBeforeIndex);

// f-004-operator-visibility-improvements (daemon-status-visibility): force the native
// shim's lazy load + ABI self-test to run now, at true process startup, rather than
// waiting for the first decode cycle. A version mismatch throws here — before the web
// host starts listening — and the retained value is ready to serve on GET /api/v1/status
// from the very first request (design.md Decision 1).
var shimVersion = Ft8Decoder.LoadedShimVersion;
startupLogger.LogInformation("Native FT8 decoder shim ABI version: {ShimVersion}.", shimVersion);

// N6: generated once, up front, so DecodeEventBus (constructed here, before WebApp.Create
// runs) carries the same app-instance scope as the sockets WebApp.Create will register.
// Threaded through to WebApp.Create, ITxEventBus, and AudioOffsetEventBus below so all four
// share one scope rather than each independently minting its own (which would defeat N6's
// scope-guard fix).
var decodeEventBus = new DecodeEventBus(appScope);
// fix-decode-filter-new-value-admission, design.md Decision 4: broadcasts a daemon-driven
// DecodeFilterState change (new-value auto-admission) to every connected client, mirroring
// POST /api/v1/decode-filter's existing broadcast. Same appScope as decodeEventBus (N6).
var decodeFilterEventBus = new DecodeFilterEventBus(appScope);
// AllTxtWriter no longer holds a reference to ICatState; the caller (decode pump) supplies
// the snapshotted dial frequency for each cycle (defect: dial-freq-snapshot, FR-032).
// PATH-LOG (FR-183): decode-paths.csv beside ALL.TXT. ALL.TXT's writer feeds it what it writes; the pump feeds it what the decoder withheld.
var decodePathLog = new DecodePathLogWriter(configStore, loggerFactory.CreateLogger<DecodePathLogWriter>());
var allTxtWriter = new AllTxtWriter(configStore, loggerFactory.CreateLogger<AllTxtWriter>(), decodePathLog);
// NOISE-HUM (FR-187, FR-188): the broadcaster of the per-window level and hum numbers, and noise-levels.csv beside ALL.TXT. The monitor itself is registered with the
// web host's services below (it needs the PTT key tracker, which DI constructs), and the pump is handed it once the host has started.
var noiseEventBus    = new NoiseEventBus(appScope);
var noiseLevelWriter = new NoiseLevelWriter(configStore, loggerFactory.CreateLogger<NoiseLevelWriter>());

// Channel 1: CycleFramer → (float[] Pcm, DateTime CycleStart, double? DialFrequencyMHz) windows → decode pump
// CycleFramer records the cycle-start timestamp AND the dial frequency snapshot at window-open
// time. The decode pump compares the snapshot against the current live frequency; if they differ
// the cycle audio spans two bands and the window is discarded (defect: dial-freq-snapshot).
// Channel 2: decode pump → DecodeEventBus (direct call, no channel needed)
// Channel 3a: decode pump → QsoAnswererService (bounded, DropOldest — answerer must never block decode).
// Channel 3b: decode pump → QsoCallerService  (bounded, DropOldest — same rationale).
//   Both channels carry DecodeBatch so the authoritative UTC cycle-start is always available;
//   avoids the fallback-to-UtcNow bug (D-TX-UI-004).  The decode pump fan-outs to both channels;
//   QsoControllerRouter activates the appropriate service via IsActive flags.
// late-batches-in-qso (D1): up to 3 batches per cycle reach each QSO service, so the capacity is 8, not 2 (see LateBatch).
// COH-FALLBACK step 4 (R14), REMOVE-CLASSIC: the larger capacity is always in force: 7 batches per cycle (the partial pass's batch included) x 2 + 2 = 16.
// It used to follow decoder.coherentFallbackEnabled, which is true under the lean engine with the default config; the setting is gone, so the answer is a constant
// (see LateBatch.CreateQsoQueue). DropOldest and the single writer are unchanged.
var qsoAnswererChannel = LateBatch.CreateQsoQueue(() => true);
var qsoCallerChannel   = LateBatch.CreateQsoQueue(() => true);
var qsoHoundChannel    = LateBatch.CreateQsoQueue(() => true);

// Channel 3d (psk-reporter-upload, #262): decode pump → PskReporterService. ALL the batches of a cycle must reach it, so it gets the
// sizing rule of the QSO queues (16 with the coherent fallback on, 8 off, DropOldest) and NOT the capacity-2 channel above, which
// would drop batch 1 under the batches that follow it. Reuses QsoBatchQueue (Reader/Writer, trimming writer); separate instance.
var pskReporterChannel = LateBatch.CreateQsoQueue(() => true);   // R14, REMOVE-CLASSIC: a constant, as the two QSO queues above

// Channel 3c: decode pump → ExternalReportingService (bounded, DropOldest — same rationale as
// the two channels above). Dedicated rather than a DecodeEventBus subscription (design.md
// originally sketched the latter, but DecodeEventBus is a one-way WebSocket broadcaster with no
// subscriber surface) — mirrors the existing per-consumer decode-batch-channel pattern exactly.
var externalReportingChannel = Channel.CreateBounded<DecodeBatch>(new BoundedChannelOptions(2)
{
    FullMode     = BoundedChannelFullMode.DropOldest,
    SingleWriter = true,
    SingleReader = true,
});

var framerOutput = Channel.CreateBounded<(float[] Pcm, DateTime CycleStart, double? DialFrequencyMHz)>(new BoundedChannelOptions(2)
{
    FullMode     = BoundedChannelFullMode.DropOldest,
    SingleWriter = true,
    SingleReader = true,
});

// decodes-before-slot-end (FR-131): the framer's partial windows. One slot, newest wins: a partial window that could not be taken in time is worthless.
var partialOutput = Channel.CreateBounded<PartialWindow>(new BoundedChannelOptions(1)
{
    FullMode     = BoundedChannelFullMode.DropOldest,
    SingleWriter = true,
    SingleReader = true,
});

// one-pipeline-owner-266 (FR-097, FR-098): the ONE owner of the capture pipeline. It alone constructs the CycleFramer, holds the
// framer slot, starts and stops capture, resets the monitors and holds the semaphore that serialises every start/stop path (config
// save, capture retry, shutdown). Every caller asks it to ReconcileAsync; it converges on the configuration read inside the semaphore.
var pipeline = PipelineController.Create(
    configStore,
    captureManager,
    clock,
    loggerFactory,
    // dial frequency snapshot at window-open time
    dialFreqProvider: () => WebApp.ResolveEffectiveFrequency(catState, configStore.Current),
    framerOutput.Writer,
    resetMonitors: () =>
    {
        audioMonitor.Reset();
        dataFlowMonitor.Reset();
        spectrumAnalyser.Reset();
    },
    logger: startupLogger,
    partialOutput: partialOutput.Writer,
    // FR-131: read once per window, where the framer snapshots the dial frequency.
    partialPassProvider: () =>
    {
        var decoder = configStore.Current.Decoder ?? new DecoderConfig();
        return (decoder.PartialPassEnabled, decoder.PartialPassAtSeconds);
    });

// capture-device-reresolution #187: the one place all three automatic capture-start paths
// (startup, CaptureFailed, watchdog — the latter two registered just below) converge — see
// CaptureAutoStartCoordinator's own doc comment for the no-double-restart/no-deadlock reasoning.
// startCaptureAsync forwards to the PipelineController (forceRestart: the retry stops and starts again).
// Must be declared before CaptureFailed/restartPipeline below, which reference it directly.
var captureAutoStart = new CaptureAutoStartCoordinator(
    configStore,
    captureDeviceProvider,
    captureRecoveryState,
    isCapturing:       () => captureManager.IsCapturing,
    startCaptureAsync: (_, _) => pipeline.ReconcileAsync("capture-retry", forceRestart: true),
    logger:            startupLogger);

// Surface inner capture faults to the operator and auto-restart the pipeline.
// Audio capture must always be running (Captain's directive).
// Registered here (after all closed-over variables are declared) so the
// lambda's forward references resolve correctly at compile time.
//
// capture-device-reresolution #187 (design.md Decisions 1/4): the actual retry — re-resolving
// the device, backing off, and re-attempting — is delegated to captureAutoStart. This replaces
// the old flat-5s-delay, no-re-resolution retry that let a rotated device ID retry forever with
// nothing to show for it.
captureManager.CaptureFailed += ex =>
{
    startupLogger.LogError(ex,
        "Audio capture failed on '{Device}': {Message}",
        configStore.Current.AudioDeviceFriendlyName ?? configStore.Current.AudioDeviceId,
        ex.Message);

    if (configStore.Current.AudioDeviceId is null) return;

    captureRecoveryState.RecordFailedAttempt(ex.Message, deviceUnavailable: false);
    _ = Task.Run(() => captureAutoStart.RunAsync(applyBackoffDelay: true));
};

// S6: watchdog restart action. Wraps the re-resolution + restart attempt so the ticker
// (CaptureHealthMonitor.TickOnceAsync, #188) can await it without itself sleeping.
// capture-device-reresolution #187 (design.md Decision 4): the watchdog now shares the same
// backoff-delayed retry as CaptureFailed above, rather than restarting immediately — both
// increment the one consecutiveCaptureFailures counter the backoff schedule reads.
Func<Task> restartPipeline = () => Task.Run(async () =>
{
    try
    {
        var device      = configStore.Current.AudioDeviceId;
        var displayName = configStore.Current.AudioDeviceFriendlyName ?? device;
        startupLogger.LogWarning(
            "Watchdog: audio silent for 15 s while capturing on '{Device}' — restarting pipeline.",
            displayName);
        captureRecoveryState.RecordFailedAttempt(
            $"Watchdog: no audio chunk received for 15 s on '{displayName}'.", deviceUnavailable: false);
        await captureAutoStart.RunAsync(applyBackoffDelay: true);
    }
    catch (Exception ex)
    {
        startupLogger.LogError(ex,
            "Watchdog pipeline restart failed on device '{Device}': {Message}",
            configStore.Current.AudioDeviceFriendlyName ?? configStore.Current.AudioDeviceId,
            ex.Message);
    }
});

// ── Capture-health ticker (capture-stall-detection-unattended #188, design.md Decision 1) ──
//
// B3/S6: AudioWatchdog is the singleton restart trigger — one instance shared by every window
// evaluation, never per-connection (a per-connection instance would let N connected clients each
// independently reach the threshold, causing N concurrent restarts).
//
// CaptureHealthMonitor is the single daemon-lifetime owner of the 5 s per-window evaluation: it
// consumes dataFlowMonitor and ticks audioWatchdog exactly once per window, regardless of
// connected WebSocket client count (including zero) — replacing the old per-connection heartbeat
// loop in WebSocketHub.HandleAsync, which ran zero times unattended and over-ticked the watchdog
// with N ≥ 2 clients connected. Constructed here (not inside WebApp.Create) so its stop can be
// sequenced inside the PipelineController's shutdown guard below, before captureManager is
// disposed (design Risk 4) — ownership of that ordering belongs to this file, which already owns
// the guard, not to WebApp.Create.
var audioWatchdog = new AudioWatchdog(
    isCapturing: () => captureManager.IsCapturing,
    onRestart:   restartPipeline,
    threshold:   3);

var captureHealthMonitor = new CaptureHealthMonitor(
    isCapturing:     () => captureManager.IsCapturing,
    dataFlowMonitor: dataFlowMonitor,
    watchdog:        audioWatchdog,
    logger:          loggerFactory.CreateLogger<CaptureHealthMonitor>());
captureHealthMonitor.Start();

// ── LAN remote-access policy selection (lan-remote-access phase) ──────────────
//
// Read RemoteAccessConfig from the loaded config and register the appropriate
// IBindPolicy and IAuthPolicy singletons before WebApp.Create is called (D6).
// The bind address is set once at Kestrel startup and cannot change without a restart.
// remote-daemon-restart: that restart no longer requires physical/console access — see
// POST /api/v1/system/restart and the Settings → Advanced "Restart Daemon" action.

var remoteAccess = configStore.Current.RemoteAccess;

// SEC-001: Refuse to start when LAN mode is enabled without a passphrase.
// An empty passphrase would register NullAuthPolicy and leave every endpoint
// open to any device on the local network.
if (!LanModeValidator.IsValid(remoteAccess, out var lanError))
{
    startupLogger.LogCritical("{Error}", lanError);
    return 1;
}

IBindPolicy bindPolicy = remoteAccess.Enabled
    ? new LanBindPolicy(loggerFactory.CreateLogger<LanBindPolicy>())
    : new LoopbackBindPolicy(loggerFactory.CreateLogger<LoopbackBindPolicy>());

IAuthPolicy authPolicy = (remoteAccess.Enabled && !string.IsNullOrEmpty(remoteAccess.Passphrase))
    ? new PassphraseAuthPolicy(remoteAccess.Passphrase)
    : new NullAuthPolicy();

startupLogger.LogInformation(
    "Transmitting: tx.transmitAllowed={TransmitAllowed}.",
    configStore.Current.Tx?.TransmitAllowed ?? true);

startupLogger.LogInformation(
    "Remote access: Enabled={Enabled} → bind={BindPolicy}, auth={AuthPolicy}.",
    remoteAccess.Enabled,
    bindPolicy.GetType().Name,
    authPolicy.GetType().Name);

// cycle-audio-archive: set by the AddSingleton factory below the moment DI first constructs the
// service — see cycleArchiveDroppedCyclesProvider's remarks a few lines down for why this
// indirection (rather than closing over `app` or the later `cycleArchiveService` local) is needed.
CycleArchiveService? cycleArchiveServiceRef = null;

// Create and configure the web application.
var app = WebApp.Create(
    port,
    appScope:                   appScope,
    bindPolicy:                 bindPolicy,
    configStore:                configStore,
    frequencyStore:             frequencyStore,
    propModeStore:              propModeStore,
    audioProviderFactory:       sp => new PlatformAudioDeviceProvider(
                                          sp.GetRequiredService<ILoggerFactory>()),
    audioOutputProviderFactory: sp => new PlatformAudioOutputDeviceProvider(
                                          sp.GetRequiredService<ILoggerFactory>()),
    captureManager:       captureManager,
    dataFlowMonitor:      dataFlowMonitor,
    captureHealthMonitor: captureHealthMonitor,
    captureRecoveryState: captureRecoveryState,
    catState:             catState,
    configureLogging:     ConfigureLogging,
    shimVersion:          shimVersion,
    // f-005-hash-table-saturation-diagnostic (D2): live provider so GET /api/v1/status can
    // report the native hash-table reject count mid-session (it changes over time, unlike
    // the fixed shimVersion above).
    hashTableRejectCountProvider: () => ft8Decoder.GetHashTableRejectCount(),
    // cycle-audio-archive: live provider, same rationale as hashTableRejectCountProvider above.
    // Cannot close over `app` (the variable this very Create(...) call is assigning) or the
    // `cycleArchiveService` local resolved further below — neither exists yet at this point in
    // Program.cs. Instead reads cycleArchiveServiceRef, set by the AddSingleton factory inside
    // configureServices the moment DI first constructs the singleton — guaranteed to have
    // happened by the time any real status request can arrive (Kestrel is not yet listening).
    cycleArchiveDroppedCyclesProvider: () => cycleArchiveServiceRef?.DroppedCycles ?? 0,
    // capture-loss-instrument: process-lifetime loss counters (arecord overruns, capture-channel drops).
    captureLossProvider:  () => captureManager.GetLossSnapshot(),
    configureServices:    services =>
    {
        // Register the auth policy selected above (daemon wins over WebApp.Create default).
        services.AddSingleton<IAuthPolicy>(authPolicy);
        services.AddSingleton(loggingPipeline);
        // ILogFileSource (log-viewer): lets WebApp.cs read the active log file path
        // without OpenWSFZ.Web depending on OpenWSFZ.Daemon.
        services.AddSingleton<ILogFileSource>(loggingPipeline);
        services.AddSingleton(allTxtWriter);
        services.AddHostedService<LogRotationService>();

        // Frequency store DI wiring (FR-042).
        services.AddSingleton<IFrequencyStore>(frequencyStore);

        // Prop mode store DI wiring (qso-log-dialog).
        services.AddSingleton<IPropModeStore>(propModeStore);

        // Callsign grammar / region store DI wiring (f-002-callsign-structure-region-lookup).
        services.AddSingleton<ICallsignGrammarStore>(callsignGrammarStore);
        services.AddSingleton<ICallsignRegionStore>(callsignRegionStore);

        // engagement-target-validation: gates TX-engagement targets (manual engage-decode,
        // auto-answer arming, responder matching) against the region-anchored grammar check.
        // Reuses the two stores just registered above — no separate configuration.
        services.AddSingleton<IEngagementTargetValidator, EngagementTargetValidator>();

        // Worked-before index DI wiring (qso-confirmation). AdifLogWriter picks this up via
        // constructor injection to register newly-logged QSOs into the live index.
        services.AddSingleton<IWorkedBeforeIndex>(workedBeforeIndex);

        // Region-data-refresh fetch/convert DI wiring (region-lookup-data-refresh, f-006).
        services.AddSingleton<ICountryFileSource>(countryFileSource);
        services.AddSingleton<ICountryFileConverter>(countryFileConverter);

        // CAT DI wiring (tasks 11.1–11.3, FR-031).
        // Register the CatState singleton under both its concrete type (for
        // CatPollingService to call internal Update) and the ICatState interface
        // (for any future consumer that only needs the read side).
        services.AddSingleton(catState);
        services.AddSingleton<ICatState>(catState);

        // CatPollingService registered as a singleton so ICatTuner (FR-045) can
        // be resolved from DI by the web layer.  Also wired as IHostedService
        // so the ASP.NET Core host starts and stops it automatically.
        // Rig control (issue #252): shared rig state and keyed flag, the optional rigctld supervisor
        // (registered BEFORE CatPollingService so it starts first and the child is up before CAT
        // connects) and the read/write seams. With every new setting at its default nothing here
        // changes behaviour (supervisor Disabled, guard a pass-through, rig fields null).
        services.AddSingleton<RigState>();
        services.AddSingleton<IRigState>(sp => sp.GetRequiredService<RigState>());
        services.AddSingleton<PttKeyTracker>();
        services.AddSingleton<IPttKeyState>(sp => sp.GetRequiredService<PttKeyTracker>());
        // NOISE-HUM (FR-187): measures each full window off the decode path; "keyed at any point in the window" comes from the tracker's latched key-down / key-up instants.
        services.AddSingleton(sp => new NoiseMonitor(
            sp.GetRequiredService<PttKeyTracker>().WasKeyedBetween,
            noiseLevelWriter.AppendAsync,
            noiseEventBus.Publish,
            loggerFactory.CreateLogger<NoiseMonitor>()));
        services.AddSingleton<INoiseHistory>(sp => sp.GetRequiredService<NoiseMonitor>());
        // FR-144: colour palettes live in their own files, in palettes/ beside the configuration file.
        services.AddSingleton(sp => new PaletteStore(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, "palettes"),
            Path.Combine(AppContext.BaseDirectory, "web", "palette-tokens.json"),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<PaletteStore>()));

        // FR-140: after a restart, the supervisor and CAT wait for the replaced instance to exit.
        services.AddSingleton<IPreviousInstance>(sp => new OpenWSFZ.Daemon.PreviousInstanceGate(
            options.RelaunchedFromPid,
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<OpenWSFZ.Daemon.PreviousInstanceGate>()));
        services.AddSingleton<IRigctldProcessStarter, RigctldProcessStarter>();
        services.AddSingleton<RigctldSupervisor>();
        services.AddSingleton<IRigctldLaunchState>(sp => sp.GetRequiredService<RigctldSupervisor>());
        services.AddHostedService(sp => sp.GetRequiredService<RigctldSupervisor>());

        services.AddSingleton<CatPollingService>();
        services.AddSingleton<IRigController>(sp => sp.GetRequiredService<CatPollingService>());
        services.AddSingleton<IRigControlsView>(sp => sp.GetRequiredService<CatPollingService>());
        services.AddSingleton<ICatTuner>(sp => sp.GetRequiredService<CatPollingService>());
        services.AddSingleton<ICatController>(sp => sp.GetRequiredService<CatPollingService>());
        // ICatPttGate (task 6.4, FR-056): the narrow seam CatPttController depends on so
        // PTT commands are always serialised against the poll loop — see CatPollingService's
        // class remarks and design.md Decision 1 of the cat-tx-ptt change.
        services.AddSingleton<ICatPttGate>(sp => sp.GetRequiredService<CatPollingService>());
        services.AddHostedService(sp => sp.GetRequiredService<CatPollingService>());

        // PTT controller (task 4.5, extended by cat-tx-ptt task 11.1, FR-056): a three-way
        // switch on AppConfig.Ptt.Method selects exactly one IPttController implementation
        // at startup, falling back to AudioOnlyPttController/NullPttController per the
        // existing WASAPI_SUPPORTED platform gating when WASAPI is unavailable or the
        // configured Method is unrecognised (design.md Decision 6 — matches the existing
        // CatConfig.RigModel unknown-value handling, FR-034). A missing ptt config key
        // defaults to Method = "AudioVox", preserving today's behaviour exactly.
        // CA1416: suppressed — the CatCommand/SerialRtsDtr branches are only compiled when
        //         WASAPI_SUPPORTED is defined, which is set exclusively on Windows targets
        //         (see .csproj) — same rationale as the pre-existing AudioVox branch.
        // Changing Ptt.Method takes effect only on the next daemon restart (this switch runs
        // once, before the host is built) — remote-daemon-restart: that restart no longer
        // requires physical/console access, see POST /api/v1/system/restart and the
        // Settings → Advanced "Restart Daemon" action.
#pragma warning disable CA1416
#if WASAPI_SUPPORTED
        // Issue #252 (FR-116): the selected controller is registered under its own type and wrapped
        // by RigPttGuard, which is ALWAYS installed (a pass-through that tracks the keyed state when
        // the interlock is off).
        Func<IServiceProvider, IPttController> innerPtt;
        var pttKind = PttControllerSelector.Resolve(configStore.Current.Ptt.Method, startupLogger);
        services.AddSingleton(new PttRuntimeInfo(pttKind.ToString()));   // FR-137
        switch (pttKind)
        {
            case PttControllerKind.CatCommand:
                services.AddSingleton<CatPttController>();
                innerPtt = sp => sp.GetRequiredService<CatPttController>();
                break;
            case PttControllerKind.SerialRtsDtr:
                services.AddSingleton<SerialRtsDtrPttController>();
                innerPtt = sp => sp.GetRequiredService<SerialRtsDtrPttController>();
                break;
            default:
                services.AddSingleton<AudioOnlyPttController>();
                innerPtt = sp => sp.GetRequiredService<AudioOnlyPttController>();
                break;
        }
#else
        services.AddSingleton<NullPttController>();
        services.AddSingleton(new PttRuntimeInfo(PttRuntimeInfo.None));   // FR-137: no TX here
        Func<IServiceProvider, IPttController> innerPtt = sp => sp.GetRequiredService<NullPttController>();
#endif
        services.AddSingleton<IPttController>(sp => new RigPttGuard(
            innerPtt(sp),
            sp.GetRequiredService<IConfigStore>(),
            sp.GetRequiredService<IRigState>(),
            sp.GetRequiredService<PttKeyTracker>(),
            sp.GetRequiredService<ILoggerFactory>().CreateLogger<RigPttGuard>(),
#if WASAPI_SUPPORTED
            // FR-139: only where TX exists at all.
            outputDevices: sp.GetService<IAudioOutputDeviceProvider>()));
#else
            outputDevices: null));
#endif
#pragma warning restore CA1416

        // IDaemonRelauncher (remote-daemon-restart, task 4.x): the narrow seam
        // POST /api/v1/system/restart depends on so it can trigger a self re-exec without
        // OpenWSFZ.Web depending on the Daemon assembly (mirrors ICatController above).
        // daemon-background-mode (task 6.2): constructed via a factory (rather than the plain
        // AddSingleton<IDaemonRelauncher, DaemonRelauncher>() this replaces) so the current
        // instance's own options.IsBackgroundWorker — closed over from the outer Program.cs
        // scope, same style as authPolicy/catState/etc. above — is captured once and threaded
        // through to every TrySpawnReplacement() call.
        services.AddSingleton<IDaemonRelauncher>(sp => new DaemonRelauncher(
            sp.GetRequiredService<ILogger<DaemonRelauncher>>(), options.IsBackgroundWorker));

        // QSO controller and ADIF log writer.
        // N6: constructed with the shared appScope (closed over from the outer Program.cs
        // scope, consistent with allTxtWriter/loggingPipeline/callsignRegionStore etc. below)
        // rather than letting the DI container default-construct these types, so their
        // WebSocketHub.Broadcast* calls carry the same scope as decodeEventBus and the
        // sockets WebApp.Create registers.
        services.AddSingleton<ITxEventBus>(new TxEventBus(appScope));
        services.AddSingleton(new AudioOffsetEventBus(appScope));
        services.AddSingleton<AdifLogWriter>();

        // gridtracker-udp-reporting: ExternalReportingService registered unconditionally
        // (inert by default — opens no sockets until externalReporting.enabled=true with at
        // least one enabled target). Reads decode batches from its own dedicated channel
        // (declared above, fed by the decode pump below) and is resolved lazily by
        // QsoLoggedNotifyingAdifWriter and by IQsoController/IExternalReplyTarget consumers
        // via IServiceProvider (see ExternalReportingService's class remarks for why this must
        // be lazy rather than a constructor dependency — it avoids a DI construction cycle
        // through IAdifLogWriter below).
        // ICallsignRegionStore is passed so the absolute, non-configurable synthetic/unknown-
        // region exclusion (Captain's directive — see ExternalReportingService's class remarks)
        // can resolve a bare partner callsign's region for Status/QSOLogged, which (unlike
        // outbound Decode) carry only a callsign string with no pre-resolved DecodeResult.Region.
        services.AddSingleton(sp => new ExternalReportingService(
            externalReportingChannel.Reader,
            sp.GetRequiredService<IConfigStore>(),
            sp,
            sp.GetRequiredService<ILogger<ExternalReportingService>>(),
            sp.GetService<ICatState>(),
            sp.GetService<ICallsignRegionStore>()));
        services.AddHostedService(sp => sp.GetRequiredService<ExternalReportingService>());

        // psk-reporter-upload (#262): registered unconditionally and INERT until pskReporter.enabled is true (no socket, no DNS, no
        // timer, nothing queued). Reads its own queue (pskReporterChannel above), fed by the decode pump.
        services.AddSingleton(sp =>
        {
            var store = sp.GetRequiredService<IConfigStore>();
            return new OpenWSFZ.Daemon.PskReporter.PskReporterService(
                pskReporterChannel.Reader,
                store,
                new OpenWSFZ.Ft8.SystemClock(),
                (host, port) => new OpenWSFZ.Daemon.PskReporter.UdpPskTransport(host, port),
                () =>
                {
                    var tx = store.Current.Tx ?? new TxConfig();
                    return new OpenWSFZ.Daemon.PskReporter.PskIdentity(
                        tx.Callsign ?? "", tx.Grid ?? "", store.Current.PskReporter?.AntennaInformation ?? "",
                        $"OpenWSFZ {OpenWSFZ.Web.AssemblyVersion.Get()}",
                        store.Current.PskReporter?.Locator ?? "");
                },
                sp.GetRequiredService<ILogger<OpenWSFZ.Daemon.PskReporter.PskReporterService>>());
        });
        services.AddHostedService(sp => sp.GetRequiredService<OpenWSFZ.Daemon.PskReporter.PskReporterService>());
        services.AddSingleton<IPskReporterStatusSource>(sp => sp.GetRequiredService<OpenWSFZ.Daemon.PskReporter.PskReporterService>());

        // cycle-audio-archive: registered unconditionally (inert by default — mode Off writes
        // nothing and creates no directory). The decode pump below resolves the same singleton
        // and calls TryEnqueue non-blockingly after each cycle (design.md Decision 2).
        // Also stashes the instance into cycleArchiveServiceRef (captured from the outer Program.cs
        // scope) so cycleArchiveDroppedCyclesProvider above can read it live.
        services.AddSingleton(sp =>
        {
            var svc = new CycleArchiveService(
                sp.GetRequiredService<IConfigStore>(),
                sp.GetRequiredService<ILogger<CycleArchiveService>>());
            cycleArchiveServiceRef = svc;
            return svc;
        });
        services.AddHostedService(sp => sp.GetRequiredService<CycleArchiveService>());

        // IAdifLogWriter resolves to a decorator so every ADIF write (direct-write path AND
        // WebApp's POST /api/v1/tx/log-qso) also emits an outbound QSOLogged datagram — see
        // QsoLoggedNotifyingAdifWriter's class remarks.
        services.AddSingleton<IAdifLogWriter>(sp => new QsoLoggedNotifyingAdifWriter(
            sp.GetRequiredService<AdifLogWriter>(),
            sp.GetRequiredService<ExternalReportingService>()));

        // H6 AP decode (D-001): register the ft8Decoder instance as IApConstraintSink so
        // the active QSO controller can arm/disarm AP constraints during active QSO sessions.
        services.AddSingleton<IApConstraintSink>(ft8Decoder);

        // QSO controller — router pattern (Call CQ, task 11.4).
        // Both services are always registered and run as HostedServices; each gets its own
        // dedicated decode channel so they never compete for batches.  QsoControllerRouter
        // activates the appropriate service via IsActive flags and acts as the IQsoController
        // proxy.  Runtime role switching (Call CQ) is thus possible without a daemon restart.
        var txRole = configStore.Current.Tx?.Role ?? TxRole.Answerer;

        // Issues #313/#314: the register of recent completions and saves, shared by the answerer, the
        // caller and the save endpoint.
        services.AddSingleton(new RecentQsoRegister(BandTable.DeriveBand));

        services.AddSingleton<QsoAnswererService>(sp => {
            var svc = new QsoAnswererService(
                qsoAnswererChannel.Reader,
                sp.GetRequiredService<IConfigStore>(),
                sp.GetRequiredService<IPttController>(),
                sp.GetRequiredService<ITxEventBus>(),
                sp.GetRequiredService<IAdifLogWriter>(),
                sp.GetRequiredService<AudioOffsetEventBus>(),
                sp.GetRequiredService<ILogger<QsoAnswererService>>(),
                sp.GetService<IApConstraintSink>(),
                sp.GetService<ICatState>(),
                sp.GetService<IDecodeFilterStore>(),
                sp.GetService<IEngagementTargetValidator>(),
                sp.GetService<ICallsignGrammarStore>());
            // Set IsActive immediately so the service behaves correctly from the first batch.
            svc.IsActive = (txRole == TxRole.Answerer);
            svc.Register = sp.GetRequiredService<RecentQsoRegister>();
            return svc;
        });

        services.AddSingleton<QsoCallerService>(sp => {
            var svc = new QsoCallerService(
                qsoCallerChannel.Reader,
                sp.GetRequiredService<IConfigStore>(),
                sp.GetRequiredService<IPttController>(),
                sp.GetRequiredService<ITxEventBus>(),
                sp.GetRequiredService<IAdifLogWriter>(),
                sp.GetRequiredService<AudioOffsetEventBus>(),
                sp.GetRequiredService<ILogger<QsoCallerService>>(),
                sp.GetService<IApConstraintSink>(),
                sp.GetService<ICatState>(),
                sp.GetService<IDecodeFilterStore>(),
                sp.GetService<IEngagementTargetValidator>());
            svc.IsActive = (txRole == TxRole.Caller);
            svc.Register = sp.GetRequiredService<RecentQsoRegister>();
            return svc;
        });

        // Hound mode (FR-154 to FR-158): a third role behind the router, on the same PTT controller, event bus and ADIF writer.
        // It does nothing until the operator switches Hound mode on and picks a Fox.
        services.AddSingleton<QsoHoundService>(sp => {
            var svc = new QsoHoundService(
                qsoHoundChannel.Reader,
                sp.GetRequiredService<IConfigStore>(),
                sp.GetRequiredService<IPttController>(),
                sp.GetRequiredService<ITxEventBus>(),
                sp.GetRequiredService<IAdifLogWriter>(),
                sp.GetRequiredService<ILogger<QsoHoundService>>(),
                sp.GetService<ICatState>(),
                sp.GetService<IEngagementTargetValidator>(),
                sp.GetService<IWorkedBeforeIndex>());   // FR-163: "already in your log on this band" is asked in Prepare
            svc.Register = sp.GetRequiredService<RecentQsoRegister>();
            return svc;
        });

        // Router is registered as:
        //   QsoControllerRouter — resolved by its own DI factory (the root singleton)
        //   IQsoController      — all existing consumers (WebApp status/enable/abort/etc.)
        //   IQsoRoleSwitcher    — call-cq endpoint in WebApp (avoids a Daemon→Web circular ref)
        services.AddSingleton<QsoControllerRouter>();
        services.AddSingleton<IQsoController>(sp => sp.GetRequiredService<QsoControllerRouter>());
        services.AddSingleton<IQsoRoleSwitcher>(sp => sp.GetRequiredService<QsoControllerRouter>());
        //   IHoundModeController — the Hound switch and the Fox pick in WebApp
        services.AddSingleton<IHoundModeController>(sp => sp.GetRequiredService<QsoControllerRouter>());
        // IExternalReplyTarget (gridtracker-udp-reporting): the inbound Reply handler in
        // ExternalReportingService resolves this to route by whichever role is active.
        services.AddSingleton<IExternalReplyTarget>(sp => sp.GetRequiredService<QsoControllerRouter>());

        // IExternalReportingRelayTarget (external-reporting-single-connection): the seam
        // POST /api/v1/external-reporting/relay resolves so a follower's relayed batch reaches
        // this leader's own single-consumer dispatch queue without OpenWSFZ.Web depending on
        // OpenWSFZ.Daemon — mirrors IExternalReplyTarget immediately above.
        services.AddSingleton<IExternalReportingRelayTarget>(sp => sp.GetRequiredService<ExternalReportingService>());

        // Both services run as HostedServices; the inactive one discards batches cheaply.
        services.AddHostedService(sp => sp.GetRequiredService<QsoAnswererService>());
        services.AddHostedService(sp => sp.GetRequiredService<QsoCallerService>());
        services.AddHostedService(sp => sp.GetRequiredService<QsoHoundService>());
    });

// ── Lifecycle hooks ──────────────────────────────────────────────────────────

app.Lifetime.ApplicationStarted.Register(() =>
{
    // daemon-background-mode (task 4.3, design.md Decision 6 / daemon-host's modified
    // "Welcome banner on startup" requirement): a background worker has no console to write
    // to (stdout is not guaranteed valid after detachment) — WelcomeBannerEmitter itself skips
    // the write when isBackgroundWorker is true, relying on the Information-level log line
    // immediately below, which for a background worker reaches the forced-on file sink
    // (task 7.x) instead.
    WelcomeBannerEmitter.Emit(port, options.IsBackgroundWorker);
    startupLogger.LogInformation("OpenWSFZ started on port {Port}.", port);

    // remote-daemon-restart (task 3.3, daemon-host spec: "Startup with the flag is logged") —
    // this instance was spawned to replace another as part of an API-initiated restart.
    if (options.RelaunchedFromPid is { } replacedPid)
        startupLogger.LogInformation(
            "This instance was started as a relaunch, replacing PID {ReplacedPid}.", replacedPid);

    // ── Apply initial decoder parameters before the first decode cycle (task 5.2) ─
    // Null decoder key in config is treated as calibrated defaults (new DecoderConfig()).
    var initialDecoder = configStore.Current.Decoder ?? new DecoderConfig();
    ft8Decoder.SetDecodeParams(
        initialDecoder.KMinScorePass2,
        initialDecoder.OsdCorrThreshold,
        initialDecoder.OsdNhardMax);
    ft8Decoder.SetCoherentFallbackAudio(initialDecoder.CoherentFallbackAudio);   // COH-FB-AUDIO: default Both (key absent = Both); read once per cycle
    ft8Decoder.SetStartCutRetry(initialDecoder.StartCutRetry);   // START-CUT (FR-168): default true (key absent = ON; explicit false = off)
    ft8Decoder.SetOsdRescue(initialDecoder.OsdRescue);   // OSD-RESCUE (FR-174): default true (key absent = ON; explicit false = off); read once per cycle
    ft8Decoder.SetOsdRescueOrder3(initialDecoder.OsdRescueOrder3);   // OSD-RESCUE3 (FR-185): default true
    ft8Decoder.SetOsdWeak(initialDecoder.OsdWeak);       // OSD-WEAK (FR-177): default true (key absent = ON; explicit false = off); read once per cycle
    ft8Decoder.SetOsdShowUnconfirmed(initialDecoder.OsdShowUnconfirmed);   // OSD-ACT (FR-181): default false; read once per cycle
    ft8Decoder.SetCoherentFallbackPrimaryUngated(initialDecoder.CoherentFallbackPrimaryUngated);   // T1-ROUND0 (FR-152): default true (key absent = ON; explicit false = off)
    ft8Decoder.SetCoherentFallbackResidualUngated(initialDecoder.CoherentFallbackResidualUngated);   // COH-GATE-G R-F4: default true (key absent = ON; explicit false = off); read once per cycle
    ft8Decoder.SetCqApEnabled(initialDecoder.CqApEnabled);   // CQ-AP: default false (key absent = OFF); read once per cycle
    ft8Decoder.SetCoherentFallbackResidualCandidates(initialDecoder.CoherentFallbackResidualCandidates);   // COH-RES-CAND: default false (key absent = off); read once per cycle
    ft8Decoder.SetCrossCyclePrior(initialDecoder.CrossCyclePrior);   // XC-BUILD: default false (key absent = off); read once per cycle
    ft8Decoder.SetCrossCyclePriorShadow(initialDecoder.CrossCyclePriorShadow);   // XC-BUILD shadow null: default false; read once per cycle
    ft8Decoder.SetLeanThreads(initialDecoder.ResolveThreads(Environment.ProcessorCount));   // the lean engine's workers: 0 = auto = min(logical processors, 16), else 1 to 16
    ft8Decoder.SetEffort(initialDecoder.GetEffortKind());   // DR-2 step 2d: default normal (key absent or unknown = normal); read once per cycle

    // fr020-webtestfactory-audio-capture-leak: resolve IConfigStore via DI (post-Build()),
    // not the raw pre-DI `configStore` local, so a WebApplicationFactory-hosted test host's
    // IConfigStore substitution (WebTestFactory) actually governs this decision. In production
    // this is the exact same instance (WebApp.cs registers `configStore` itself as the
    // IConfigStore singleton), so behaviour is unchanged there. Mirrors the DI-resolved
    // IConfigStore pattern already used elsewhere in this file (app.Services.GetRequiredService
    // below, and sp.GetRequiredService<IConfigStore>() at :609,:624,:652,:670).
    var autoStartConfigStore = app.Services.GetRequiredService<IConfigStore>();
    var deviceName = autoStartConfigStore.Current.AudioDeviceId;
    if (deviceName is not null && autoStartConfigStore.Current.DecodingEnabled)
        // capture-device-reresolution #187: startup auto-start now goes through the same
        // resolve-then-act path as the other two automatic paths (design.md Decision 1's outcome
        // table), so a device ID that rotated while the daemon was stopped (the 2026-08-03
        // incident) is adopted on start rather than retried dead forever. applyBackoffDelay:
        // false — "the first startup attempt SHALL NOT be delayed" (design D4).
        _ = Task.Run(() => captureAutoStart.RunAsync(applyBackoffDelay: false));

    // Decode-pump: reads completed PCM windows, decodes, broadcasts results.
    // A3: pass the application stopping token so ReadAllAsync exits promptly on
    // shutdown rather than waiting for the current DecodeAsync to finish.
    var stoppingToken = app.Lifetime.ApplicationStopping;
    // fix-decode-filter-new-value-admission, design.md Decision 1/4: resolved once here (not
    // per-cycle) — the decode pump calls AdmitNewValues per decode, before the QSO-controller
    // fan-out, so automation benefits from admission on the same cycle it occurred.
    var decodeFilterStore = app.Services.GetRequiredService<IDecodeFilterStore>();
    // cycle-audio-archive: resolved once here (not per-cycle), mirroring decodeFilterStore above.
    var cycleArchiveService = app.Services.GetRequiredService<CycleArchiveService>();
    var noiseMonitor = app.Services.GetRequiredService<NoiseMonitor>();
    // sub-feas-speed-redesign two-stage publish (design.md D9): the pump body lives in DecodePump so it can be tested without the host. REMOVE-CLASSIC: every window
    // goes through the staged entry: round 0 is published as batch 1, the later batches follow through the same sinks as they exist.
    // NOTE: the decode is deliberately NOT passed the stopping token, exactly as before (shutdown waits for it).
    var decodePump = new DecodePump(new DecodePumpDependencies(
        CurrentDialFrequency:     () => (double?)WebApp.ResolveEffectiveFrequency(catState, configStore.Current),
        FallbackDialFrequency:    () => configStore.Current.DecodeLog?.DialFrequencyMHz ?? 0.0,
        DeriveBand:               BandTable.DeriveBand,
        DecodeStaged:             (pcm, cycleStart, band, publishBatch, _) =>
                                      ft8Decoder.DecodeStagedAsync(pcm, cycleStart, band, publishBatch),
        ApplyNoiseSuppression:    results => DecodeNoiseSuppressionFilter.Apply(
                                      results, configStore.Current.DecodeNoiseSuppression, callsignRegionStore),
        PublishToPanel:           results => decodeEventBus.Publish(results),
        AppendAllTxt:             (cycleStart, dialFreq, results) => allTxtWriter.AppendAsync(cycleStart, dialFreq, results),
        EnqueueArchive:           cycleArchiveService.TryEnqueue,
        AdmitNewValues:           decodeFilterStore.AdmitNewValues,
        PublishFilterState:       state => decodeFilterEventBus.Publish(state),
        AnswererChannel:          qsoAnswererChannel.Writer,
        CallerChannel:            qsoCallerChannel.Writer,
        ExternalReportingChannel: externalReportingChannel.Writer,
        Logger:                   startupLogger)
    {
        PskReporterChannel = pskReporterChannel.Writer,
        HoundChannel       = qsoHoundChannel.Writer,
        LogWithheld        = (cycleStart, dialFreq) => decodePathLog.AppendWithheldAsync(cycleStart, dialFreq, ft8Decoder.TakeWithheld()),
        MeasureNoise       = noiseMonitor.Offer,
        // FR-131: the partial pass shares the pump's sinks and its decode gate.
        Partial = new PartialPassDependencies(
            Decode:     (pcm, captured, cycleStart, band, budgetMs, ct) => ft8Decoder.DecodePartialAsync(pcm, captured, cycleStart, band, budgetMs, ct),
            CutSeconds: () => DecoderConfig.ClampPartialPassAtSeconds((configStore.Current.Decoder ?? new DecoderConfig()).PartialPassAtSeconds),
            UtcNow:     () => clock.UtcNow),
    });
    _ = Task.Run(() => decodePump.RunPartialAsync(partialOutput.Reader.ReadAllAsync(stoppingToken), stoppingToken));
    _ = Task.Run(() => decodePump.RunAsync(
        framerOutput.Reader.ReadAllAsync(stoppingToken),
        stoppingToken));

});

// Reconcile the pipeline when the device or DecodingEnabled changes via POST /api/v1/config. These two locals only decide WHETHER to
// ask the controller (so an unrelated save never acts); what the controller then does follows the configuration it reads itself.
string?       lastSavedDevice     = configStore.Current.AudioDeviceId;
bool          lastSavedEnabled    = configStore.Current.DecodingEnabled;
// Track the last applied logging state so the OnSaved handler below can skip
// Apply() on saves that only touch non-logging fields (e.g. Cat.LastPolledFrequencyMHz
// from FR-039).  LoggingConfig is a sealed record, so == is value equality.
LoggingConfig lastLoggingConfig   = configStore.Current.Logging ?? new LoggingConfig();
LogLevel      lastLogConsoleLevel = logLevel;
configStore.OnSaved += newConfig =>
{
    // ── Decoder params update (decoder-settings-page, task 5.1) ─────────────
    // Apply the new decoder parameters immediately so the next decode cycle
    // picks them up.  Null decoder is treated as calibrated defaults.
    var dec = newConfig.Decoder ?? new DecoderConfig();
    ft8Decoder.SetDecodeParams(dec.KMinScorePass2, dec.OsdCorrThreshold, dec.OsdNhardMax);
    ft8Decoder.SetCoherentFallbackAudio(dec.CoherentFallbackAudio);   // COH-FB-AUDIO: next cycle
    ft8Decoder.SetStartCutRetry(dec.StartCutRetry);   // START-CUT (FR-168): next cycle
    ft8Decoder.SetOsdRescue(dec.OsdRescue);   // OSD-RESCUE (FR-174): next cycle
    ft8Decoder.SetOsdRescueOrder3(dec.OsdRescueOrder3);   // OSD-RESCUE3 (FR-185): default true
    ft8Decoder.SetOsdWeak(dec.OsdWeak);       // OSD-WEAK (FR-177): next cycle
    ft8Decoder.SetOsdShowUnconfirmed(dec.OsdShowUnconfirmed);   // OSD-ACT (FR-181): next cycle
    ft8Decoder.SetCoherentFallbackPrimaryUngated(dec.CoherentFallbackPrimaryUngated);   // T1-ROUND0 (FR-152): next cycle
    ft8Decoder.SetCoherentFallbackResidualUngated(dec.CoherentFallbackResidualUngated);   // COH-GATE-G R-F4: next cycle
    ft8Decoder.SetCqApEnabled(dec.CqApEnabled);   // CQ-AP: next cycle
    ft8Decoder.SetCoherentFallbackResidualCandidates(dec.CoherentFallbackResidualCandidates);   // COH-RES-CAND: next cycle
    ft8Decoder.SetCrossCyclePrior(dec.CrossCyclePrior);   // XC-BUILD: next cycle
    ft8Decoder.SetCrossCyclePriorShadow(dec.CrossCyclePriorShadow);   // XC-BUILD shadow null: next cycle
    ft8Decoder.SetLeanThreads(dec.ResolveThreads(Environment.ProcessorCount));   // DR-2 step 2a: next cycle
    ft8Decoder.SetEffort(dec.GetEffortKind());   // DR-2 step 2d: next cycle
    // Re-apply the Serilog pipeline only when logging-related settings actually
    // change, so that non-logging saves (e.g. Cat.LastPolledFrequencyMHz) do not
    // create a spurious new log file and reset the active sink.
    //
    // File-sink enable/disable and file log level take effect immediately: the
    // loggerFactory and ASP.NET host both resolve Log.Logger dynamically (null
    // passed to SerilogLoggerFactory / AddSerilog), so Apply()'s replacement of
    // Log.Logger is visible to all ILogger<T> consumers without a restart.
    // Console log level still requires a restart (SetMinimumLevel is fixed at
    // host-build time and has no runtime equivalent without a full LevelSwitch).
    var newConsoleLevel  = Enum.TryParse<LogLevel>(newConfig.LogLevel,
        ignoreCase: true, out var nl) ? nl : LogLevel.Information;
    var newLoggingConfig = newConfig.Logging ?? new LoggingConfig();
    if (newLoggingConfig != lastLoggingConfig || newConsoleLevel != lastLogConsoleLevel)
    {
        lastLoggingConfig   = newLoggingConfig;
        lastLogConsoleLevel = newConsoleLevel;
        // daemon-background-mode: this hot-reload path is a second call site to Apply() beyond
        // the bootstrap one above — options.IsBackgroundWorker must be propagated here too, or a
        // background worker's console sink (deliberately never configured at startup, task 7.1)
        // gets silently reconfigured the moment ANY logging-related setting is saved (including
        // just the console log-level dropdown, unrelated to file logging), reintroducing exactly
        // the invalid-Console-handle risk (post-FreeConsole() on Windows) design.md Decision 4
        // exists to avoid.
        loggingPipeline.Apply(
            newLoggingConfig, consoleLevel: newConsoleLevel,
            suppressConsoleSink: options.IsBackgroundWorker);
    }

    var newDevice  = newConfig.AudioDeviceId;
    var newEnabled = newConfig.DecodingEnabled;

    // Level-triggered (FR-097): one call, whatever changed; the controller reads the current configuration inside its semaphore, so
    // concurrent saves cannot leave it on a stale one. A device change while decoding is off is saved only (FR-098).
    if (newDevice == lastSavedDevice && newEnabled == lastSavedEnabled) return;
    lastSavedDevice  = newDevice;
    lastSavedEnabled = newEnabled;

    _ = Task.Run(async () =>
    {
        try
        {
            await pipeline.ReconcileAsync("config");
        }
        catch (Exception ex)
        {
            startupLogger.LogError(ex,
                "Audio pipeline failed to reconcile after a configuration change (device '{Device}').", newDevice);
        }
    });
};

// Stop pipeline and dispose on application shutdown.
// Note: WebApp.Create registers an ApplicationStopping hook (AbortAll) that fires first
// (registration order), immediately aborting all WebSocket connections.  By the time this
// callback runs, the browser UI is already dark.
app.Lifetime.ApplicationStopping.Register(() =>
{
    startupLogger.LogInformation(
        "Application stopping — aborting WebSocket connections and shutting down capture pipeline.");

    // B2: the controller's shutdown waits for any in-progress reconcile to complete before tearing down,
    // so shutdown cannot race with a concurrent CaptureFailed / watchdog / config restart; later reconciles do nothing.
    try
    {
        // Order is unchanged: health monitor (capture-stall-detection-unattended #188, design.md Risk 4: stop the ticker BEFORE
        // captureManager is disposed, or the watchdog could fire a restart into a pipeline that is mid-teardown), framer,
        // decoder dispose (sub-feas-speed-redesign A3: the decode pump has stopped, so no fit is in flight; free the native
        // residual-pass workspace pool now rather than leave it to process exit), capture stop, capture dispose.
        pipeline.ShutdownAsync(
            stopHealthMonitor: () => captureHealthMonitor.DisposeAsync().AsTask(),
            disposeDecoder:    () => ft8Decoder.Dispose(),
            disposeCapture:    async () =>
            {
                await captureManager.DisposeAsync();
            }).GetAwaiter().GetResult();
        framerOutput.Writer.TryComplete();
        partialOutput.Writer.TryComplete();

        // f-005-hash-table-saturation-diagnostic (D2): read the session's final native
        // hash-table reject count once at graceful shutdown and log it, so table
        // saturation can be confirmed or ruled out during endurance-run review without a
        // live diagnostic query. The decode pump has already stopped by this point, so no
        // torn read of the process-global counter is possible. Logged BEFORE loggingPipeline
        // is disposed so the line reaches the file sink. HashTableRejectCountReporter swallows
        // any native/ABI fault so a best-effort diagnostic read can never block shutdown.
        HashTableRejectCountReporter.Report(startupLogger, () => ft8Decoder.GetHashTableRejectCount());

        loggingPipeline.Dispose();    // flush buffered file events before process exit
    }
    catch (Exception ex)
    {
        startupLogger.LogError(ex, "Shutdown of the capture pipeline failed.");
    }
});

// FR-159 (#354): every daemon starts disarmed. Done here, after the store and the logger exist and before app.StartAsync()/RunAsync()
// starts the hosted QSO services, so no service can scan a decode batch while a stale tx.autoAnswer=true is still stored.
await StartDisarm.ApplyAsync(app.Services.GetRequiredService<IConfigStore>(), startupLogger);

// Load (or create) frequencies.json before starting the web host (FR-042, task 3.3).
await frequencyStore.LoadAsync();

// Load (or create) prop-modes.json before starting the web host (qso-log-dialog).
await propModeStore.LoadAsync();

// Load (or create) callsign-grammar.json / callsign-regions.json before starting the
// web host (f-002-callsign-structure-region-lookup) — Ft8Decoder is already constructed
// with references to these stores, so this must complete before the first decode cycle.
await callsignGrammarStore.LoadAsync();
await callsignRegionStore.LoadAsync();

// Build the worked-before index from ADIF.log before starting the web host
// (qso-confirmation) — Ft8Decoder is already constructed with a reference to it, so this
// must complete before the first decode cycle. Depends on callsignRegionStore above having
// already loaded (entity/continent resolution for each logged callsign).
await workedBeforeIndex.LoadAsync();

// remote-daemon-restart (task 3.4): a relaunched instance retries a bind conflict while the
// instance it is replacing finishes its own graceful shutdown; an ordinary cold start (no
// --relaunched-from) fails immediately on a bind conflict, exactly as before this change.
if (options.RelaunchedFromPid is not null)
{
    var started = await DaemonStartup.StartWithBindRetryAsync(
        () => app.StartAsync(), port, startupLogger);
    if (!started)
        return 1;

    await app.WaitForShutdownAsync();
}
else
{
    await app.RunAsync();
}
return 0;

// ── Helper methods ───────────────────────────────────────────────────────────

// Public partial Program class — type anchor for WebApplicationFactory<Program> in tests.
public partial class Program { }
