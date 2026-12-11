using System.Text.Json;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Config;

/// <summary>
/// Loads configuration from a JSON file at construction time (creating the
/// file with defaults if absent) and writes it atomically via temp-file-then-rename.
/// </summary>
public sealed class JsonConfigStore : IConfigStore
{
    private readonly string                   _path;
    private readonly ILogger<JsonConfigStore>? _logger;
    private volatile AppConfig                _current;

    // Serializes SaveAsync so concurrent callers (e.g. WebApp.cs's explicit /tx/abort save
    // racing SafeAbortToIdleAsync's own save, or CatPollingService's independent polling
    // save) queue instead of both calling File.Move onto the same destination path at once.
    // Windows transiently denies a second File.Move targeting a path that another
    // File.Move/replace onto that same path is mid-flight on, throwing
    // UnauthorizedAccessException — see dev-tasks/2026-07-10-config-store-concurrent-save-race.md.
    private readonly SemaphoreSlim _saveLock = new(1, 1);

    /// <param name="path">Resolved config file path (from <see cref="ConfigPathResolver"/>).</param>
    /// <param name="logger">Optional logger.  When <c>null</c> the store operates silently.</param>
    public JsonConfigStore(string path, ILogger<JsonConfigStore>? logger = null)
    {
        _path    = path;
        _logger  = logger;
        _current = Load(path);
        // Note: Load() runs before the logger exists when called at bootstrap before
        // the log level is known.  Bootstrap warnings fall back to Console.Error.
    }

    /// <inheritdoc/>
    public AppConfig Current => _current;

    /// <inheritdoc/>
    public event Action<AppConfig>? OnSaved;

    /// <inheritdoc/>
    public void ForceCurrentInMemory(AppConfig config) => _current = config;

    /// <inheritdoc/>
    public async Task SaveAsync(AppConfig config, CancellationToken ct = default)
    {
        // Belt-and-braces guard: SaveAsync is the one true chokepoint all persistence
        // goes through, not just the POST /api/v1/config handler. Mirrors the same
        // STJ source-gen null-vs-initialiser guard applied at load time (see Load()
        // below) and at the HTTP write path (WebApp.cs) so that any caller building a
        // partial AppConfig can never persist (or hand back via Current) a null Ptt.
        //
        // Falls back to the already-persisted _current.Ptt rather than a hardcoded
        // new PttConfig(): a caller may build a config without that section (web/js/settings.js
        // posts "ptt" only when the operator changed it, FR-137), and a hardcoded default would
        // then silently revert ptt.method (e.g. "CatCommand") to "AudioVox" — the exact
        // stuck-on-VOX symptom this guard exists to prevent. Only falls back further to
        // new PttConfig() if _current.Ptt is itself somehow null, which should not happen given
        // Load()'s own guard below.
        if (config.Ptt is null)
            config = config with { Ptt = _current.Ptt ?? new PttConfig() };

        // Belt-and-braces guard, second section (dev-tasks/2026-07-28-fix-cycle-audio-archive-
        // null-config-crash.md): the same reasoning as the Ptt guard immediately above applies to
        // CycleAudioArchive. Load() has guarded this section since it was added (2026-07-26), but
        // SaveAsync — "the one true chokepoint" per the class remark above — did not, so a null
        // CycleAudioArchive built by any caller (WebApp.cs's own guard is the primary fix, this is
        // defence in depth for every other caller of SaveAsync) was persisted to disk verbatim and
        // installed live into _current, crashing every subsequent CycleArchiveService.TryEnqueue
        // call. Falls back to the already-persisted _current.CycleAudioArchive (not a hardcoded
        // fresh default) for the same reason as Ptt: there is no Settings-page UI for this section
        // yet, so a hardcoded default would silently revert an operator's configured archive mode
        // on every unrelated save.
        if (config.CycleAudioArchive is null)
            config = config with { CycleAudioArchive = _current.CycleAudioArchive ?? new CycleAudioArchiveConfig() };

        // Issue #199: a decoder section created from nothing (the store holds none) can never
        // have held a legacy 60, so no 60 -> 40 migration is pending for it and the marker is
        // true. Without this, a first save that creates the section with the marker false is
        // reverted by Load's M2 migration on the next restart if osdNhardMax is 60.
        if (_current.Decoder is null && config.Decoder is { } createdDecoder)
            config = config with
            {
                Decoder = createdDecoder with
                {
                    Nhard40MigrationApplied = true,
                    Nhard24MigrationApplied = true,
                },
            };

        // RemoteAccess (dev-tasks/2026-07-28-fix-cycle-audio-archive-null-config-crash.md §4):
        // same belt-and-braces reasoning as CycleAudioArchive above, bundled in as a one-line
        // fix. A fresh default (not a _current fallback) is correct here — see the matching
        // comment in WebApp.cs for why this section doesn't share Ptt/CycleAudioArchive's
        // "no UI, so preserve whatever's on disk" concern.
        if (config.RemoteAccess is null)
            config = config with { RemoteAccess = new RemoteAccessConfig() };

        var dir = Path.GetDirectoryName(_path)
            ?? throw new InvalidOperationException($"Cannot determine directory for '{_path}'.");

        Directory.CreateDirectory(dir);

        // Serialize the write-then-rename critical section across concurrent callers.
        // See _saveLock's declaration for why this is necessary.
        await _saveLock.WaitAsync(ct);
        try
        {
            // Write to a temp file in the same directory, then rename atomically.
            var tmp = Path.Combine(dir, Path.GetRandomFileName());
            try
            {
                await using (var stream = new FileStream(
                    tmp,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    useAsync: true))
                {
                    await JsonSerializer.SerializeAsync(
                        stream,
                        config,
                        ConfigJsonContext.Default.AppConfig,
                        ct);
                }

                File.Move(tmp, _path, overwrite: true);
                _current = config;
                _logger?.LogInformation("Configuration saved to '{Path}'.", _path);
                OnSaved?.Invoke(config);
            }
            catch
            {
                // Clean up the temp file on failure; re-throw so the caller knows.
                try { File.Delete(tmp); } catch { /* best-effort */ }
                throw;
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// REMOVE-CLASSIC: the <c>decoder</c> keys the classic decoder owned and that no longer exist, as they were spelled in the config file. A key found in a stored
    /// file is ignored, named once in the start-up log and not written again by the next save.
    /// </summary>
    internal static readonly IReadOnlyList<string> RemovedDecoderKeys =
    [
        "engine", "leanEngineMigrationApplied",
        "subtractionEnabled", "subtractionOnMigrationApplied", "subtractionMaxThreads",
        "decodingDepth",
        "coherentFallbackEnabled", "coherentFallbackMultiSet",
        "lateSubtractionRound",
        "earlyDecodeEnabled", "earlyDecodeCutSeconds",
    ];

    /// <summary>
    /// REMOVE-CLASSIC: the removed keys present in the <c>decoder</c> section of <paramref name="json"/>, in the order of <see cref="RemovedDecoderKeys"/>
    /// (key names only: a value is never read). An unreadable document, a file without a <c>decoder</c> object and a decoder section without such a key give an empty list.
    /// </summary>
    internal static IReadOnlyList<string> FindRemovedDecoderKeys(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("decoder", out var decoder)
                || decoder.ValueKind != JsonValueKind.Object)
                return [];

            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in decoder.EnumerateObject())
                present.Add(property.Name);
            return RemovedDecoderKeys.Where(present.Contains).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>REMOVE-CLASSIC: the one start-up line that names the removed keys found (names only, never values).</summary>
    internal static string FormatRemovedDecoderKeysLine(IReadOnlyList<string> keys)
        => $"[OpenWSFZ] decoder: ignoring removed settings {string.Join(", ", keys)} " +
           $"(the classic decoder was removed in v{RemovedInVersion}); they are dropped on the next save.";

    private static string RemovedInVersion
    {
        get
        {
            var v = typeof(JsonConfigStore).Assembly.GetName().Version;
            return v is null ? "?" : $"{v.Major}.{v.Minor}";
        }
    }

    private static AppConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            CreateDefault(path);
            return new AppConfig();
        }

        try
        {
            var json   = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.AppConfig)
                ?? new AppConfig();

            // REMOVE-CLASSIC: the decoder section of a file written by an older build may hold settings that no longer exist. They are ignored (the
            // deserialiser skips unknown keys), logged ONCE by name (never by value) and dropped on the next save, which serialises the record without them.
            var removedDecoderKeys = FindRemovedDecoderKeys(json);
            if (removedDecoderKeys.Count > 0)
                Console.Error.WriteLine(FormatRemovedDecoderKeysLine(removedDecoderKeys));

            // Migrate legacy audioDeviceName → audioDeviceId (p7 field rename).
            if (config.AudioDeviceId is null)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("audioDeviceName", out var legacy) &&
                    legacy.ValueKind == JsonValueKind.String)
                {
                    config = config with { AudioDeviceId = legacy.GetString() };
                }
            }

            // Guard against STJ source-generation overriding the property initialiser
            // with null when the "logging" key is absent from older config files.
            if (config.Logging is null)
                config = config with { Logging = new LoggingConfig() };

            // Same guard for the newer "decodeLog" key (absent in config files created
            // before p9; STJ source-gen sets the property to null instead of new()).
            if (config.DecodeLog is null)
                config = config with { DecodeLog = new DecodeLogConfig() };

            // "remoteAccess" key is absent in config files written before the lan-remote-access
            // phase.  STJ source-gen may set the non-nullable init property to null rather than
            // using the property initialiser (= new()) when the key is missing from JSON — same
            // behaviour as "logging" and "decodeLog" above.  Apply the same null guard.
            if (config.RemoteAccess is null)
                config = config with { RemoteAccess = new RemoteAccessConfig() };

            // "decodeNoiseSuppression" key is absent in config files written before the
            // decode-noise-suppression phase. Same STJ source-gen null-vs-initialiser guard as
            // "logging"/"decodeLog"/"remoteAccess" above.
            if (config.DecodeNoiseSuppression is null)
                config = config with { DecodeNoiseSuppression = new DecodeNoiseSuppressionConfig() };

            // "externalReporting" key is absent in config files written before the
            // gridtracker-udp-reporting change. Same STJ source-gen null-vs-initialiser guard as
            // "logging"/"decodeLog"/"remoteAccess"/"decodeNoiseSuppression" above.
            if (config.ExternalReporting is null)
                config = config with { ExternalReporting = new ExternalReportingConfig() };

            // "cycleAudioArchive" key is absent in config files written before the
            // cycle-audio-archive change. Same STJ source-gen null-vs-initialiser guard as
            // "logging"/"decodeLog"/"remoteAccess"/"decodeNoiseSuppression"/"externalReporting"
            // above.
            if (config.CycleAudioArchive is null)
                config = config with { CycleAudioArchive = new CycleAudioArchiveConfig() };

            // "pskReporter" key is absent in config files written before the psk-reporter-upload change (#262).
            // Same STJ source-gen null-vs-initialiser guard as above; the default is inert (enabled = false).
            if (config.PskReporter is null)
                config = config with { PskReporter = new PskReporterConfig() };

            // "ptt" key is absent in config files written before the cat-tx-ptt change.
            // Same STJ source-gen null-vs-initialiser guard as
            // "logging"/"decodeLog"/"remoteAccess"/"decodeNoiseSuppression"/"externalReporting"
            // above. Defaulting to new PttConfig() (Method = "AudioVox") preserves today's
            // VOX-only behaviour exactly (FR-056).
            if (config.Ptt is null)
                config = config with { Ptt = new PttConfig() };

            // "cat" key is intentionally nullable: absent in config files written before p16.
            // Null is the correct default (CAT disabled); no guard needed — consumers use
            // (config.Cat ?? new CatConfig()) to get a non-null value.

            // "tx" key is intentionally nullable: absent in config files written before
            // ft8-qso-answerer-v1.  Null is the correct default (TX subsystem uses defaults);
            // consumers use (config.Tx ?? new TxConfig()).  When the key is present we clamp
            // out-of-range values and warn the operator.
            if (config.Tx is { } tx)
            {
                bool clamped = false;
                if (tx.RetryCount < 0)
                {
                    Console.Error.WriteLine(
                        $"[OpenWSFZ] WARNING: tx.retryCount = {tx.RetryCount} is invalid (minimum 0); clamped to 0.");
                    tx      = tx with { RetryCount = 0 };
                    clamped = true;
                }
                if (tx.RetryCount > 200)
                {
                    Console.Error.WriteLine(
                        $"[OpenWSFZ] WARNING: tx.retryCount = {tx.RetryCount} exceeds maximum (200); clamped to 200.");
                    tx      = tx with { RetryCount = 200 };
                    clamped = true;
                }
                if (tx.WatchdogMinutes < 1)
                {
                    Console.Error.WriteLine(
                        $"[OpenWSFZ] WARNING: tx.watchdogMinutes = {tx.WatchdogMinutes} is below minimum (1); clamped to 1.");
                    tx      = tx with { WatchdogMinutes = 1 };
                    clamped = true;
                }
                if (tx.WatchdogMinutes > 60)
                {
                    Console.Error.WriteLine(
                        $"[OpenWSFZ] WARNING: tx.watchdogMinutes = {tx.WatchdogMinutes} exceeds maximum (60); clamped to 60.");
                    tx      = tx with { WatchdogMinutes = 60 };
                    clamped = true;
                }
                if (clamped)
                    config = config with { Tx = tx };
            }

            // One write for all the one-time migrations below (the nhard 40 and 24 migrations): each
            // sets its "no migration pending" marker (#199) and the file is written back at most once.
            var migrationDirty = false;

            // M2 migration (NHARD40-DEFAULT, 2026-09-12): a persisted exactly-60
            // osdNhardMax becomes 40 once, with a marker (Nhard40MigrationApplied) that
            // stops it re-applying after an operator deliberately sets 60 again. An
            // absent "decoder" key, or a decoder object missing "osdNhardMax", already
            // resolves to the new code default (40) via DecoderConfig's own
            // [JsonConstructor] parameter default — nothing to migrate, no marker to set;
            // the property pattern below only matches when config.Decoder is non-null.
            if (config.Decoder is { OsdNhardMax: 60, Nhard40MigrationApplied: false })
            {
                config = config with
                {
                    Decoder = config.Decoder with
                    {
                        OsdNhardMax             = 40,
                        Nhard40MigrationApplied = true,
                    },
                };
                Console.Error.WriteLine(
                    "[OpenWSFZ] osdNhardMax: migrated persisted default 60 -> 40 " +
                    "(NHARD40-DEFAULT arm, 2026-09-12). Set decoder.osdNhardMax " +
                    "explicitly to restore 60.");
                migrationDirty = true;
            }
            else if (config.Decoder is { Nhard40MigrationApplied: false })
            {
                // Issue #199: the marker means "no migration is pending for this install".
                // A decoder section whose osdNhardMax is not exactly 60 has nothing to migrate,
                // so the marker is set (and persisted once) here too. Otherwise an operator's
                // later deliberate osdNhardMax 60 would match { 60, false } on the next restart
                // and be reverted to 40. Idempotent: once true, later loads write nothing.
                config = config with
                {
                    Decoder = config.Decoder with { Nhard40MigrationApplied = true },
                };
                migrationDirty = true;
            }

            // OSD-FIX R4 migration (2026-10-09): a persisted exactly-40 osdNhardMax becomes 24 once. Evaluated on the
            // result of the M2 step above, so a legacy 60 with no markers chains 60 -> 40 -> 24 in one Load. The marker
            // (Nhard24MigrationApplied) means "no 40 -> 24 migration is pending" (the #199 rule): it is also set, with the
            // value untouched, for any decoder section whose value is not 40, so a later deliberate 40 is never re-migrated.
            // Validated on replay of one 40 m night (860 cycles); not measured live - see DecoderConfig.OsdNhardMax.
            if (config.Decoder is { OsdNhardMax: 40, Nhard24MigrationApplied: false })
            {
                config = config with
                {
                    Decoder = config.Decoder with
                    {
                        OsdNhardMax             = 24,
                        Nhard24MigrationApplied = true,
                    },
                };
                Console.Error.WriteLine(
                    "[OpenWSFZ] osdNhardMax: migrated persisted default 40 -> 24 " +
                    "(OSD-FIX TEST F-GO, 2026-10-09). Set decoder.osdNhardMax to override.");
                migrationDirty = true;
            }
            else if (config.Decoder is { Nhard24MigrationApplied: false })
            {
                config = config with
                {
                    Decoder = config.Decoder with { Nhard24MigrationApplied = true },
                };
                migrationDirty = true;
            }

            // Written back immediately, once, unlike the legacy-rename guards above (which are
            // idempotent and don't need to persist themselves every load): without a disk write
            // the markers never survive a restart. Same temp-file-then-rename crash-safety as an
            // operator-triggered SaveAsync — see WriteAtomic's own remarks.
            if (migrationDirty)
                WriteAtomic(path, config);

            return config;
        }
        catch (Exception ex)
        {
            // Corrupt / unreadable config — return defaults and do not overwrite so the
            // operator can inspect and recover the file.  Log to stderr so the problem
            // is visible at startup without requiring a full logging stack.
            Console.Error.WriteLine(
                $"[OpenWSFZ] WARNING: config file '{path}' could not be read ({ex.GetType().Name}: {ex.Message}). " +
                "Using defaults — the file has NOT been overwritten.");
            return new AppConfig();
        }
    }

    /// <summary>
    /// Writes <paramref name="config"/> to <paramref name="path"/> atomically via
    /// temp-file-then-rename — the same crash-safety discipline <see cref="SaveAsync"/>
    /// uses for every other write to this file, factored out as a static helper so
    /// <see cref="Load"/>'s own M2 migration write-back (which runs before the instance —
    /// and its <see cref="_saveLock"/> — exists, at bootstrap, single-threaded, before any
    /// concurrent caller is possible) is exactly as crash-safe as an operator-triggered
    /// save.
    /// </summary>
    private static void WriteAtomic(string path, AppConfig config)
    {
        var dir = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException($"Cannot determine directory for '{path}'.");

        Directory.CreateDirectory(dir);

        var tmp = Path.Combine(dir, Path.GetRandomFileName());
        try
        {
            using (var stream = new FileStream(
                tmp,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                useAsync: false))
            {
                JsonSerializer.Serialize(stream, config, ConfigJsonContext.Default.AppConfig);
            }

            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // Clean up the temp file on failure; re-throw so the caller (Load(), at
            // bootstrap) knows — matching SaveAsync's own failure handling.
            try { File.Delete(tmp); } catch { /* best-effort */ }
            throw;
        }
    }

    private static void CreateDefault(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // Include cat, tx, remoteAccess, and decoder sections with explicit defaults so the
        // operator can see all available settings without having to look up the documentation
        // (FR-031, FR-046, lan-remote-access, decoder-settings-page).
        var json = JsonSerializer.Serialize(
            new AppConfig() with
            {
                Cat               = new CatConfig(),
                Ptt               = new PttConfig(),
                Tx                = new TxConfig(),
                RemoteAccess      = new RemoteAccessConfig(),
                // Marker true: a fresh install has no legacy 60 to migrate (#199).
                Decoder           = new DecoderConfig() with { Nhard40MigrationApplied = true, Nhard24MigrationApplied = true },
                ExternalReporting = new ExternalReportingConfig(),
            },
            ConfigJsonContext.Default.AppConfig);

        File.WriteAllText(path, json);
    }
}
