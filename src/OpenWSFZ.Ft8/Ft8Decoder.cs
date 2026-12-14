using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;

namespace OpenWSFZ.Ft8;

/// <summary>
/// FT8 decoder implementing <see cref="IModeDecoder"/> via a P/Invoke binding to
/// <c>libft8.dll</c> (kgoba/ft8_lib v2.0, MIT licence).
///
/// <para>
/// The homegrown Bluestein/Costas/LDPC pipeline (p5–p11) achieved 0% recovery on
/// 42 real off-air WAVs.  This implementation delegates to the proven ft8_lib native
/// library, which implements the full WSJT-X decode pipeline including candidate
/// detection (up to 140 candidates) and soft-decision LDPC with 25 iterations.
/// </para>
///
/// <para>
/// Native shim version history (tracked via <c>FT8_SHIM_VERSION</c> / <c>ExpectedShimVersion</c>):
/// 20240001 — single-pass decode.
/// 20260001 — p15 iterative subtraction (spectrogram-domain, 2 passes).
/// 20260002 — R6 weak-signal post-correction removed (R&amp;R-001 linearity fix);
///            revert-pcm-sic: PCM-domain SIC reverted, two-pass spectrogram suppression restored.
/// 20260003 — fix-D001: PCM-domain SIC; K_MAX_PASSES = 3; carrier estimation + CP-FSK synthesis.
///            (Version skipped — was the reverted PCM-SIC; never shipped.)
/// 20260004 — fix-d001-revised: Option B soft SNR-scaled tile attenuation.
/// 20260005 — diag(D-003): ft8_get_last_noise_floor_db() TLS getter added.
/// 20260006 — fix(D-002): SNR bandwidth constant -26.0 → -26.5 dB (bias calibration).
/// 20260007 — diag-d001-three-pass-sic (H2): K_MAX_PASSES 2→3 diagnostic. REVERTED (S7 50.54%, −4.30 pp).
/// 20260008 — diag-d001-pcm-sic (H3): CP-FSK/cosine PCM-domain SIC. REJECTED (S7 40.86%, −13.98 pp).
/// 20260009 — diag-d001-h3b-gfsk-sic (H3b): GFSK quadrature PCM SIC; analytic amplitude estimator. REJECTED (S7 37.63%, −17.21 pp).
/// 20260010 — diag-d001-h4-spectrogram-reinstate (H4): spectrogram suppression reinstated; H3b call site removed; GFSK helpers retained. ACCEPTED (S7 56.99%). Active baseline; restored after H5 rejection.
/// 20260011 — diag-d001-h5-suppression-tuning (H5): suppression ramp shifted [−5,+15]→[−15,+5]. REJECTED (S7 46.24%, −10.75 pp). Over-suppression confirmed. Reverted to 20260010.
/// 20260012 — fix-d004-local-noise-floor: per-signal local noise floor replaces global histogram-median in SNR formula. Resolves D-003 (SNR under-report) and D-004 (frequency-dependent bias).
/// 20260013 — fix-seh-av-containment: __try/__except wrapper in ft8_decode_all returns -2 on AV instead of crashing. D-006 root cause still unknown.
/// 20260014 — diag-d006-minidump: MiniDumpWriteDump moved to filter-expression function so ExceptionAddress is captured before stack unwind.
/// 20260015 — fix-d006-ptr-truncation: binary patch to message.obj — MOVSXD RBX,EAX at ftx_message_decode stpcpy call site replaced with MOV RBX,RAX. Fixes 32-bit pointer truncation crash for "R " prefix messages when thread stack is above 4 GB VA boundary. D-006 RESOLVED.
/// 20260016 — fix-d006-cleanup + fix-rq2-signal-db-oob: removed ft8_av_exception_filter and MiniDumpWriteDump infrastructure; __except reverts to EXCEPTION_EXECUTE_HANDLER. Also guards signal_db loop against out-of-bounds waterfall access for signals >= 2956 Hz.
/// </para>
///
/// <para>
/// The <see cref="IModeDecoder"/> contract is unchanged: callers pass a 15-second
/// 12 kHz mono float[] and receive a list of <see cref="DecodeResult"/> records.
/// Everything else — <see cref="CycleFramer"/>, <see cref="DecodeResult"/>, ALL.TXT
/// logging — is unaffected.
/// </para>
/// </summary>
public sealed class Ft8Decoder : IModeDecoder, IApConstraintSink, IDisposable
{
    private const int   ExpectedSampleCount         = 180_000;  // 15 s × 12 000 Hz
    private const float SilenceRmsThreshold         = 1e-6f;    // all-zero codeword guard
    private const float PcmNormalisationTargetRms   = 0.20f;    // D-002 SNR-bias fix: bring PCM to a fixed RMS level before native decode

    /// <summary>
    /// Frees the native residual-pass workspace pool (sub-feas-speed-redesign A3). The daemon calls this at
    /// shutdown, after the decode pump has stopped. Idempotent, and it does not load the native library.
    /// </summary>
    public void Dispose()
    {
        _interop.SubfeasPoolShutdown();
        _interop.LeanShutdown();   // DR-2 step 2a: the lean engine's worker pool (a no-op when it was never created)
    }

    /// <summary>
    /// Hard per-cycle wall-clock budget (13 s, tasks.md runtime gate). The lean cycle's native call gets this less the publish reserve
    /// (<see cref="CoherentFallbackPublishReserve"/>); tier B, CQ-AP and the subtract-and-retry rounds stop starting work when it is spent.
    /// </summary>
    internal static readonly TimeSpan SubtractionCycleBudget = TimeSpan.FromSeconds(13);

    // Singleton default — stateless adapter; safe to share across instances.
    private static readonly IFt8NativeInterop DefaultInterop = new Ft8NativeInteropAdapter();

    /// <summary>
    /// The native FT8 decoder shim's actual loaded ABI version
    /// (f-004-operator-visibility-improvements, design.md Decision 1).
    /// Reading this property triggers the native library's lazy load + ABI self-test
    /// as a side effect if it has not already run — callers that want the ABI check to
    /// happen at daemon startup (rather than on the first decode cycle) should read this
    /// property once, early, before the web host starts accepting requests. The value is
    /// stable for the remainder of the process lifetime once read.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the native DLL cannot be loaded or the ABI version check fails — same as
    /// any other native call through <see cref="Ft8LibInterop"/>.
    /// </exception>
    public static int LoadedShimVersion => Ft8LibInterop.LoadedShimVersion;

    private readonly IClock                 _clock;
    // COH-FB-AUDIO N-1: the time source of the cycle's elapsed/budget arithmetic (BudgetClock). System in production; a test injects a fake.
    private readonly TimeProvider          _timeProvider;
    private readonly ILogger<Ft8Decoder>?   _logger;
    private readonly IFt8NativeInterop      _interop;
    private readonly ICallsignGrammarStore? _grammarStore;
    private readonly ICallsignRegionStore?  _regionStore;
    private readonly IWorkedBeforeIndex?    _workedBeforeIndex;

    // H6 AP decode (D-001): snapshot is taken inside Task.Run (same thread as DecodeAll).
    // volatile guarantees a fresh read without a lock; the reference itself is atomically
    // replaced by SetApConstraints, which is safe because writes and reads are both one
    // machine-word pointer operations on all supported platforms.
    private volatile Ft8ApConstraints? _apConstraints;

    /// <inheritdoc/>
    public void SetApConstraints(Ft8ApConstraints? constraints)
        => _apConstraints = constraints;

    /// <summary>
    /// Forwards the OSD gate parameters to the native shim so they take effect on the
    /// next decode cycle.  Thread-safe: the native setter writes to module-level globals
    /// that are only read at the start of each <c>ft8_decode_all</c> call.
    ///
    /// <para>
    /// Called from the daemon's <c>IConfigStore.OnSaved</c> handler and once at startup
    /// so that the operator's saved values override the compile-time defaults without a
    /// daemon restart.  When the caller passes <c>null</c> for <paramref name="kMinScorePass2"/>
    /// (i.e. the <c>decoder</c> config key is absent), use <c>new DecoderConfig()</c> to
    /// obtain the calibrated defaults before calling this method.
    /// </para>
    /// </summary>
    public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax)
        => _interop.SetDecodeParams(kMinScorePass2, osdCorrThreshold, osdNhardMax);

    /// <summary>osd-sign-fix (#215, shim 20260060): sets the process-global OSD sign switch (1 = corrected, 0 = previous behaviour). For the replay harness; the daemon never calls it.</summary>
    public void SetOsdSignFix(int enabled) => _interop.SetOsdSignFix(enabled);

    /// <summary>osd-sign-fix (#215, shim 20260060): reads the OSD sign switch.</summary>
    public int GetOsdSignFix() => _interop.GetOsdSignFix();

    private volatile CoherentFallbackAudio _coherentFallbackAudio = CoherentFallbackAudio.Original;   // the object starts Original; the daemon sets the configured value (default Both) before the first cycle

    /// <summary>
    /// COH-FB-AUDIO: sets <c>decoder.coherentFallbackAudio</c>. The decoder object itself starts at <see cref="CoherentFallbackAudio.Original"/> (the
    /// fallback as it was); the configured default (<c>DecoderConfig.CoherentFallbackAudio</c>, <c>Both</c> when the key is absent) reaches it through
    /// this setter, which the daemon calls before the first cycle and on every config change. Read once per decode cycle; takes effect on the next cycle.
    /// </summary>
    public void SetCoherentFallbackAudio(CoherentFallbackAudio audio)
        => _coherentFallbackAudio = audio;

    /// <summary>COH-FB-AUDIO: the audio mode the fallback uses now (the read-back of <see cref="SetCoherentFallbackAudio"/>).</summary>
    public CoherentFallbackAudio CoherentFallbackAudio => _coherentFallbackAudio;

    private volatile bool _coherentFallbackResidualUngated;   // the object itself starts false; the daemon sets the configured value (default true) before the first cycle and on every config change

    /// <summary>
    /// COH-GATE-G R-F4: sets <c>decoder.coherentFallbackResidualUngated</c>. The decoder object starts <c>false</c>; the configured default
    /// (<c>DecoderConfig.CoherentFallbackResidualUngated</c>, true when the key is absent) reaches it through this setter. <c>false</c> leaves the fallback exactly as it was. <c>true</c> admits the F1b-gated-out rows of the run that read the residual audio, in
    /// <see cref="CoherentFallbackAudio.Both"/> mode only. Read once per decode cycle; takes effect on the next cycle.
    /// </summary>
    public void SetCoherentFallbackResidualUngated(bool enabled)
        => _coherentFallbackResidualUngated = enabled;

    /// <summary>COH-GATE-G R-F4: whether the residual-run ungating is requested now (the read-back of <see cref="SetCoherentFallbackResidualUngated"/>).</summary>
    public bool CoherentFallbackResidualUngated => _coherentFallbackResidualUngated;

    private volatile bool _coherentFallbackPrimaryUngated;   // false until the daemon sets the configured value (default false) before the first cycle

    /// <summary>
    /// T1-ROUND0 (FR-151): sets <c>decoder.coherentFallbackPrimaryUngated</c>. <c>true</c>: round 0 also publishes a tier-B row whose F1b is above T1, as the residual ungating does
    /// for a residual round. It is independent of the fallback audio mode (round 0 reads the original audio in every mode) and is not sent with <c>effort = fast</c> (no tier B there).
    /// <c>false</c> leaves round 0 exactly as it was. Takes effect on the next cycle.
    /// </summary>
    public void SetCoherentFallbackPrimaryUngated(bool enabled)
        => _coherentFallbackPrimaryUngated = enabled;

    /// <summary>T1-ROUND0 (FR-151): whether the round-0 ungating is requested now (the read-back of <see cref="SetCoherentFallbackPrimaryUngated"/>).</summary>
    public bool CoherentFallbackPrimaryUngated => _coherentFallbackPrimaryUngated;

    private volatile bool _startCutRetry;   // false until the daemon sets the configured value (default true) before the first cycle

    /// <summary>
    /// START-CUT (FR-168): sets <c>decoder.startCutRetry</c>. <c>true</c>: round 0 retries a strong candidate that failed tier A with the start of its message blanked. Tier A
    /// runs in every fallback audio mode and effort, so the setting applies in all of them. Takes effect on the next cycle.
    /// </summary>
    public void SetStartCutRetry(bool enabled)
        => _startCutRetry = enabled;

    /// <summary>START-CUT (FR-168): whether the retry is requested now (the read-back of <see cref="SetStartCutRetry"/>).</summary>
    public bool StartCutRetry => _startCutRetry;

    private volatile bool _osdRescue;   // false until the daemon sets the configured value (default true) before the first cycle

    /// <summary>
    /// OSD-RESCUE (FR-174): sets <c>decoder.osdRescue</c>. <c>true</c>: round 0 of the full-window lean cycle also tries an ordered-statistics rescue, whose rows are
    /// published only through the OSD-SEEN gate (<see cref="OsdSeenGate"/>). Never set on the partial pass. Takes effect on the next cycle.
    /// </summary>
    public void SetOsdRescue(bool enabled)
        => _osdRescue = enabled;

    /// <summary>OSD-RESCUE (FR-174): whether the rescue is requested now (the read-back of <see cref="SetOsdRescue"/>).</summary>
    public bool OsdRescue => _osdRescue;

    private volatile bool _osdRescueOrder3;

    /// <summary>
    /// OSD-RESCUE3 (FR-185): sets <c>decoder.osdRescueOrder3</c>. <c>true</c>: the rescue's ordered statistics search order 3; its rows take the same path and the
    /// same gate. Requested only while <see cref="OsdRescue"/> is on. Read once per cycle.
    /// </summary>
    public void SetOsdRescueOrder3(bool enabled)
        => _osdRescueOrder3 = enabled;

    /// <summary>OSD-RESCUE3 (FR-185): whether it is set now (the read-back of <see cref="SetOsdRescueOrder3"/>).</summary>
    public bool OsdRescueOrder3 => _osdRescueOrder3;

    private volatile bool _osdWeak;   // false until the daemon sets the configured value (default true) before the first cycle

    /// <summary>
    /// OSD-WEAK (FR-177): sets <c>decoder.osdWeak</c>. <c>true</c>: round 0 of the full-window lean cycle also tries one ordered-statistics decode at weak candidates
    /// nothing decoded; its rows take the same path and the same gate as the rescue's. Independent of <see cref="SetOsdRescue"/>. Never set on the partial pass or the
    /// cross-cycle round. Takes effect on the next cycle.
    /// </summary>
    public void SetOsdWeak(bool enabled)
        => _osdWeak = enabled;

    /// <summary>OSD-WEAK (FR-177): whether it is requested now (the read-back of <see cref="SetOsdWeak"/>).</summary>
    public bool OsdWeak => _osdWeak;

    /// <summary>OSD-RESCUE (FR-172): the callsigns heard, fed every cycle so that the gate is warm when the setting is turned on.</summary>
    private readonly OsdSeenGate _osdSeen = new();

    /// <summary>OSD-ACT (FR-179): the pairs and grids heard, fed every cycle at the same point and from the same rows as the gate.</summary>
    private readonly OsdActTest _osdAct = new();

    private volatile bool _osdShowUnconfirmed;

    /// <summary>
    /// OSD-ACT (FR-181): sets <c>decoder.osdShowUnconfirmed</c>. <c>false</c> (the default): an ordered-statistics row that fails the live test is not published at all,
    /// only counted. <c>true</c>: it is published marked <see cref="DecodeResult.OsdUnconfirmed"/>. Takes effect on the next cycle.
    /// </summary>
    public void SetOsdShowUnconfirmed(bool enabled)
        => _osdShowUnconfirmed = enabled;

    /// <summary>OSD-ACT (FR-181): the read-back of <see cref="SetOsdShowUnconfirmed"/>.</summary>
    public bool OsdShowUnconfirmed => _osdShowUnconfirmed;

    private volatile bool _coherentFallbackResidualCandidates;   // the object starts false; the daemon sets the configured value (default false) before the first cycle

    /// <summary>
    /// COH-RES-CAND v2: sets <c>decoder.coherentFallbackResidualCandidates</c>. <c>false</c> (the start value, and the configured default when the key is
    /// absent) leaves every code path as it was: no extra snapshot is taken and no third run is made. <c>true</c> takes the candidate snapshot of the residual
    /// buffer's own decode and, in <see cref="CoherentFallbackAudio.Both"/> mode with a residual buffer, adds a THIRD, last coherent-fallback run (the residual
    /// audio with that snapshot) whose new-text rows are published only when their integer frequency is at most
    /// <see cref="CohFallbackAudioSelector.ResidualRunMaxFreqHz"/> Hz. The two runs of today are unchanged. Read once per decode cycle; takes effect on the next cycle.
    /// </summary>
    public void SetCoherentFallbackResidualCandidates(bool enabled)
        => _coherentFallbackResidualCandidates = enabled;

    /// <summary>COH-RES-CAND v2: whether the third fallback run is requested now (the read-back of <see cref="SetCoherentFallbackResidualCandidates"/>).</summary>
    public bool CoherentFallbackResidualCandidates => _coherentFallbackResidualCandidates;

    /// <summary>COH-RES-CAND v2: the <c>resRun=</c> values of the coherent-fallback log line (only written with the setting effective).</summary>
    internal const string ResRunRan = "ran", ResRunSkippedBudget = "skipped-budget", ResRunNoSnapshot = "no-snapshot", ResRunNoResidual = "no-residual",
        ResRunFailed = "failed";

    /// <summary>COH-RES-CAND v2: the <c>resCand=</c> values (the buffer whose own candidate list the third run read; <c>none</c> when there is no residual buffer).</summary>
    internal const string ResCandResidualR2 = "residual-R2", ResCandResidualR3 = "residual-R3", ResCandNone = "none";

    private volatile bool _cqApEnabled;   // CQ-AP: false at construction (and by default in the config); the daemon sets the configured value before the first cycle and on every config change

    /// <summary>
    /// CQ-AP: sets <c>decoder.cqApEnabled</c>. The decoder object starts <c>false</c> and so does the configured default
    /// (<c>DecoderConfig.CqApEnabled</c>, false when the key is absent). <c>false</c> leaves every code path as it was. <c>true</c> gives every candidate whose
    /// normal attempt failed one more, CQ a-priori attempt (bits 0-28 and 74-76 forced, belief propagation only) in every native decode of the cycle; its decodes
    /// carry <see cref="ApKind.Cq"/>. Read once per decode cycle; takes effect on the next cycle.
    /// </summary>
    public void SetCqApEnabled(bool enabled)
        => _cqApEnabled = enabled;

    /// <summary>CQ-AP: whether the CQ a-priori attempt is requested now (the read-back of <see cref="SetCqApEnabled"/>).</summary>
    public bool CqApEnabled => _cqApEnabled;

    // ── DR-2 step 2a: the engine switch ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    private volatile int _leanThreads = DecoderConfig.ResolveThreads(DecoderConfig.AutoThreads, Environment.ProcessorCount);
    private volatile int _effort;                            // (int)DecoderEffort; Normal (0) at construction

    /// <summary>
    /// DR-2 step 2d: sets <c>decoder.effort</c> (<see cref="DecoderEffort.Normal"/> by default). Read once per cycle and effective on the next cycle; (<see cref="DecoderEffort.Fast"/> = no tier B and one subtract-and-retry round).
    /// </summary>
    public void SetEffort(DecoderEffort effort)
        => _effort = (int)effort;

    /// <summary>DR-2 step 2d: the effort the next lean cycle will use (the read-back of <see cref="SetEffort"/>).</summary>
    public DecoderEffort Effort => (DecoderEffort)_effort;

    /// <summary>
    /// DR-2 step 2a: sets <c>decoder.threads</c>, the lean engine's worker count (clamped to 1 to 16; the caller resolves automatic first, see <see cref="DecoderConfig.ResolveThreads(int)"/>). Read once per decode cycle.
    /// </summary>
    public void SetLeanThreads(int threads)
        => _leanThreads = Math.Clamp(threads, DecoderConfig.MinThreads, DecoderConfig.MaxThreads);

    /// <summary>DR-2 step 2a: the lean engine's worker count the next cycle will use.</summary>
    public int LeanThreads => _leanThreads;

    // ── XC-BUILD (cross-cycle template stage, batch 6) ────────────────────────────────────────────────────────────────────────────────────────────
    private volatile bool _crossCyclePrior;          // the object starts false; the daemon sets the configured value (default false) before the first cycle and on every config change
    private volatile bool _crossCyclePriorShadow;    // likewise, default false
    private double _crossCyclePriorThreshold = CrossCyclePriorThresholdDefault;   // read with Volatile.Read: a double cannot be volatile
    private readonly CrossCyclePriorStore _crossCycleStore = new();
    private volatile ICrossCyclePriorProbe? _crossCycleProbe;
    private volatile bool _crossCycleColocationVeto = CrossCyclePriorColocationVetoDefault;   // R14: ON in the product
    private double _crossCyclePriorParityThreshold = CrossCyclePriorParityThresholdDefault;   // R15, read with Volatile.Read

    /// <summary>
    /// FINE-GRID (shim 20260083), the lean search the daemon runs: thin the candidate list (a candidate is dropped when an already kept, higher-scoring one lies within 6.25 Hz and
    /// 0.16 s) and search a 4 x 4 grid (time hop 0.04 s, frequency step 1.5625 Hz by zero-padding). QA's replay of 2026-11-27, thin 1 with 4 x 4 against the build before: +2.08 / +1.39 / +0.60 pp
    /// on S40 / H40 / H20, CPU about +10 %, no abandoned cycle (thin alone was mixed and is not shipped alone). Applies to the lean cycle and, through the same request, the XC round.
    /// The native defaults and <see cref="LeanCycleParams"/>'s own defaults stay off / 2 x 2.
    /// </summary>
    internal const bool LeanThin = true;

    /// <summary>The lean search grid's time oversampling (see <see cref="LeanThin"/>).</summary>
    internal const int LeanTimeOsr = 4;

    /// <summary>The lean search grid's frequency oversampling (see <see cref="LeanThin"/>).</summary>
    internal const int LeanFreqOsr = 4;

    /// <summary>
    /// XC-TE: T_E, the shipped threshold on S_E* above which a template is detected: 2.1532 (about 0.7 times the earlier 3.076041980658299), the value the <c>te70</c> replay ran (<c>--xc-te 2.1532</c>). Source: docs/decoder-rebuild/spec-xc-te.md, QA's T_E sweep against the shadow null and the te70 replay (qa/rr-study/results/2026-11-29-ap-playback/ap-playback.md section 8): on block NB at the earlier value 3 of 28,000 shadow templates were detected, at this value 4; the Captain said ship x0.7 on 2026-11-30.
    /// The earlier value, 3.076041980658299, was frozen on the TRAIN night of 2026-11-14 by QA's TR2 (the shadow null at FA* = 0.021 / K with K = 36; T_P the 10th percentile of the corroborated detections' S_P); qa/xc-build/results/xc_te_v2_full_2026-11-14.json. T_P is unchanged.
    /// Replay can set it (for example <see cref="double.PositiveInfinity"/>, which detects nothing) through <see cref="SetCrossCyclePriorThreshold"/>.
    /// </summary>
    internal const double CrossCyclePriorThresholdDefault = 2.1532;

    /// <summary>
    /// XC-BUILD R1: sets <c>decoder.crossCyclePrior</c>. <c>false</c> (the start value, and the configured default when the key is absent) leaves every code path as it was: no store write, no log line, no new
    /// allocation. <c>true</c> keeps the messages published in batches 1 to 5 of each staged cycle for 90 s and, on a staged cycle with a residual buffer, tests the messages published 30, 60 and 90 s earlier as
    /// known 79-tone templates on that buffer, publishing detections as batch 6 (<see cref="PathTemplate"/>). Read once per decode cycle; takes effect on the next cycle.
    /// </summary>
    public void SetCrossCyclePrior(bool enabled)
        => _crossCyclePrior = enabled;

    /// <summary>XC-BUILD R1: whether the template stage is requested now (the read-back of <see cref="SetCrossCyclePrior"/>).</summary>
    public bool CrossCyclePrior => _crossCyclePrior;

    /// <summary>
    /// XC-BUILD R1/R9: sets <c>decoder.crossCyclePriorShadow</c>. It has no effect unless <see cref="CrossCyclePrior"/> is on: after the live stage of such a cycle the same detector, window and threshold run on the
    /// OPPOSITE-parity priors (published 15, 45 and 75 s earlier) against the same buffer. Shadow detections are counted and logged, never published, never stored. Read once per decode cycle.
    /// </summary>
    public void SetCrossCyclePriorShadow(bool enabled)
        => _crossCyclePriorShadow = enabled;

    /// <summary>XC-BUILD R1/R9: whether the shadow null is requested now (the read-back of <see cref="SetCrossCyclePriorShadow"/>).</summary>
    public bool CrossCyclePriorShadow => _crossCyclePriorShadow;

    /// <summary>XC-BUILD R6: sets T_E for replay (TRAIN runs with +infinity, ON with the frozen value, on the same build). Internal: visible to the harness through <c>InternalsVisibleTo</c>.</summary>
    internal void SetCrossCyclePriorThreshold(double threshold)
        => Volatile.Write(ref _crossCyclePriorThreshold, threshold);

    /// <summary>XC-BUILD R6: the T_E in force now (the read-back of <see cref="SetCrossCyclePriorThreshold"/>; <see cref="CrossCyclePriorThresholdDefault"/> until set).</summary>
    internal double CrossCyclePriorThreshold => Volatile.Read(ref _crossCyclePriorThreshold);

    /// <summary>
    /// XC-BUILD R15: T_P, the shipped threshold on S_P (the statistic over frame symbols 43 to 71 at the S_E* argmax) that a template must also clear to be detected: 2.2220253019230114, frozen on the TRAIN night by QA's TR2 (T_E from the shadow null at FA* = 0.021 / K with K = 36, T_P the 10th percentile of the corroborated detections' S_P), committed before any acceptance arm; qa/xc-build/results/xc_te_v2_full_2026-11-14.json.
    /// A value chosen on the TEST night is not allowed. Replay can set it (0.0 gates nothing) through <see cref="SetCrossCyclePriorParityThreshold"/>.
    /// </summary>
    internal const double CrossCyclePriorParityThresholdDefault = 2.2220253019230114;

    /// <summary>XC-BUILD R14: the co-location veto is ON in the product (the build is default OFF as a whole, but when it is on, the veto is on).</summary>
    internal const bool CrossCyclePriorColocationVetoDefault = true;

    /// <summary>XC-BUILD R15: sets T_P for replay (TR2 runs with the veto off and T_E +infinity, the ON arms with the frozen values). Internal: visible to the harness through <c>InternalsVisibleTo</c>.</summary>
    internal void SetCrossCyclePriorParityThreshold(double threshold)
        => Volatile.Write(ref _crossCyclePriorParityThreshold, threshold);

    /// <summary>XC-BUILD R15: the T_P in force now (the read-back of <see cref="SetCrossCyclePriorParityThreshold"/>; <see cref="CrossCyclePriorParityThresholdDefault"/> until set). The harness's read-back line shows it as <c>xctp</c>.</summary>
    internal double CrossCyclePriorParityThreshold => Volatile.Read(ref _crossCyclePriorParityThreshold);

    /// <summary>XC-BUILD R14: sets the co-location veto for replay (TR2 turns it off so every live test is scored; every other arm leaves it on). Internal, like the T_E setter. Read once per decode cycle.</summary>
    internal void SetCrossCyclePriorColocationVeto(bool enabled)
        => _crossCycleColocationVeto = enabled;

    /// <summary>XC-BUILD R14: whether the veto is applied now (the read-back of <see cref="SetCrossCyclePriorColocationVeto"/>; <c>true</c> until set). The harness's read-back line shows it as <c>xcveto</c>.</summary>
    internal bool CrossCyclePriorColocationVeto => _crossCycleColocationVeto;

    /// <summary>XC-BUILD R13: the numbers-only diagnostic sink, <c>null</c> by default (the shipped build has no subscriber). Replay81 sets it through <c>InternalsVisibleTo</c>.</summary>
    internal ICrossCyclePriorProbe? CrossCyclePriorProbe
    {
        get => _crossCycleProbe;
        set => _crossCycleProbe = value;
    }

    /// <summary>XC-BUILD (for the tests): the number of messages the prior store holds. 0 for ever while the setting is OFF (R11: nothing is written).</summary>
    internal int CrossCyclePriorStoreCount => _crossCycleStore.TotalCount;

    /// <summary>
    /// COH-FALLBACK Stage 2, R7': time held back from the shared 13 s cycle budget for the work after the native fallback returns (the text
    /// unpack, the mapping and the publish of the last batch). The native run stops starting candidates at <c>budget - elapsed - this</c>.
    /// </summary>
    internal static readonly TimeSpan CoherentFallbackPublishReserve = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Return the process-lifetime count of Type 4 callsign announcements the native decoder
    /// discarded because its session-scoped callsign hash table was already at its 4096-slot
    /// capacity (f-005-hash-table-saturation-diagnostic; capacity raised from 256 to 4096 at
    /// shim 20260038, g2-hash-table-sizing-and-candidate-passband).
    /// <para>
    /// A non-zero value means the hash table saturated during this session and one or more
    /// nonstandard-callsign announcements could not be stored — the exact condition F-001's
    /// design flagged as a risk on a busy or long session.  The daemon reads this once at
    /// graceful shutdown to log a session-end summary line, and serves it live on
    /// <c>GET /api/v1/status</c> for mid-session diagnosis.  Reading has no side effects; the
    /// counter resets to 0 only on daemon restart.
    /// </para>
    /// </summary>
    public int GetHashTableRejectCount()
        => _interop.GetHashTableRejectCount();

    /// <summary>SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12DisplayingCount"/>.</summary>
    public int GetH12DisplayingCount() => _interop.GetH12DisplayingCount();

    /// <summary>SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12AmbiguousCount"/>.</summary>
    public int GetH12AmbiguousCount() => _interop.GetH12AmbiguousCount();

    /// <summary>SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12DivergentCount"/>.</summary>
    public int GetH12DivergentCount() => _interop.GetH12DivergentCount();

    /// <summary>f001-h12-unique-match-suppression (shim 20260049). See <see cref="IFt8NativeInterop.GetH12SuppressedCount"/>.</summary>
    public int GetH12SuppressedCount() => _interop.GetH12SuppressedCount();

    /// <param name="clock">Wall-clock provider for aligning cycle timestamps.</param>
    /// <param name="logger">Optional structured logger; pass null to suppress all log output.</param>
    /// <param name="grammarStore">
    /// Optional callsign shape-grammar store (<c>f-002-callsign-structure-region-lookup</c>).
    /// When <c>null</c>, <see cref="IsPlausibleMessage"/> falls back to
    /// <see cref="CallsignGrammarConfig.BuiltInDefault"/> — existing callers that do not
    /// wire this up keep today's behaviour.
    /// </param>
    /// <param name="regionStore">
    /// Optional advisory callsign region-lookup store. When <c>null</c>, every
    /// <see cref="DecodeResult.Region"/> resolves to <c>null</c> ("Unknown") — purely a GUI
    /// bycatch, never affects decode acceptance.
    /// </param>
    /// <param name="workedBeforeIndex">
    /// Optional advisory worked-before index (<c>qso-confirmation</c> capability). When
    /// <c>null</c>, every <see cref="DecodeResult.WorkedBefore"/> resolves to <c>null</c>
    /// (every checkbox unchecked) — purely a GUI bycatch, never affects decode acceptance.
    /// </param>
    public Ft8Decoder(
        IClock                  clock,
        ILogger<Ft8Decoder>?    logger            = null,
        ICallsignGrammarStore?  grammarStore      = null,
        ICallsignRegionStore?   regionStore       = null,
        IWorkedBeforeIndex?     workedBeforeIndex = null)
        : this(clock, logger, DefaultInterop, grammarStore, regionStore, workedBeforeIndex) { }

    /// <summary>
    /// Internal constructor for unit testing — allows a fake <see cref="IFt8NativeInterop"/>
    /// to be injected without loading the native DLL (accessible via
    /// <c>[assembly: InternalsVisibleTo("OpenWSFZ.Ft8.Tests")]</c>).
    /// </summary>
    internal Ft8Decoder(
        IClock                  clock,
        ILogger<Ft8Decoder>?    logger,
        IFt8NativeInterop       interop,
        ICallsignGrammarStore?  grammarStore      = null,
        ICallsignRegionStore?   regionStore       = null,
        IWorkedBeforeIndex?     workedBeforeIndex = null,
        TimeProvider?           timeProvider      = null)
    {
        _timeProvider      = timeProvider ?? TimeProvider.System;
        _clock             = clock;
        _logger            = logger;
        _interop           = interop;
        _grammarStore      = grammarStore;
        _regionStore       = regionStore;
        _workedBeforeIndex = workedBeforeIndex;
    }

    // ── IModeDecoder — backward-compatible overload ───────────────────────────
    // Infers the cycle-start timestamp from the injected clock, aligned to the
    // nearest 15-second UTC boundary.  Susceptible to a wall-clock race if the
    // calling thread is delayed past a cycle boundary; prefer the cycleStart
    // overload (supplied by CycleFramer) in production code.
    /// <inheritdoc/>
    public Task<IReadOnlyList<DecodeResult>> DecodeAsync(float[] pcm, CancellationToken ct = default)
        => DecodeAsync(pcm, AlignToCycleStart(_clock.UtcNow), currentBand: null, ct);

    // ── IModeDecoder — canonical overload (cycleStart from CycleFramer) ───────
    // Forwards to the richer currentBand-aware overload below with currentBand: null, so this
    // still satisfies IModeDecoder's exact 3-parameter signature unchanged (design.md Decision 4
    // — the new parameter is additive, not a breaking change to the interface).
    /// <inheritdoc/>
    public Task<IReadOnlyList<DecodeResult>> DecodeAsync(
        float[] pcm, DateTime cycleStart, CancellationToken ct = default)
        => DecodeAsync(pcm, cycleStart, currentBand: null, ct);

    /// <summary>
    /// Decodes one 15-second capture window, additionally threading the session's current
    /// active band into worked-before resolution (<c>qso-confirmation-band-awareness</c>
    /// design.md Decision 4). Not part of <see cref="IModeDecoder"/> — called directly on the
    /// concrete <see cref="Ft8Decoder"/> type by <c>Program.cs</c>'s decode pump, which is the
    /// one place "current band" is resolved.
    /// </summary>
    /// <param name="pcm">15 s × 12 000 Hz mono PCM samples.</param>
    /// <param name="cycleStart">UTC instant the capture window began accumulating (FR-028/R3).</param>
    /// <param name="currentBand">
    /// The session's current active band (resolved by the caller via the live-CAT-aware
    /// three-tier frequency rule, converted to a band name), or <c>null</c> when it cannot be
    /// resolved. Threaded into <see cref="IWorkedBeforeIndex.Resolve"/> so every worked-before
    /// dimension that would otherwise resolve <see cref="WorkedBeforeState.ThisBand"/> instead
    /// degrades to <see cref="WorkedBeforeState.DifferentBand"/> (if worked at all) when the
    /// current band is unresolvable.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    public Task<IReadOnlyList<DecodeResult>> DecodeAsync(
        float[]           pcm,
        DateTime          cycleStart,
        string?           currentBand,
        CancellationToken ct = default)
        => DecodeCoreAsync(pcm, cycleStart, currentBand, onFirstBatch: null, ct);

    /// <summary>
    /// The two-batch entry (design.md D9). Decodes one window and hands the caller the cycle's decodes in <b>two batches</b>:
    /// <list type="number">
    ///   <item><b>Batch 1</b> = round 0, delivered through <paramref name="publishFirstBatch"/> as soon as it has been mapped, while the later rounds go on;</item>
    ///   <item><b>Batch 2</b> = the later rounds' genuinely new decodes, mapped exactly like batch 1 (the text de-duplication set is per cycle and spans both
    ///   batches) and <b>returned</b>. An empty return means "publish nothing".</item>
    /// </list>
    /// <para>
    /// <paramref name="publishFirstBatch"/> is called <b>exactly once, always</b> (an empty batch 1 is a real cycle: the answerer, caller and ALL.TXT count it).
    /// A silent cycle or a native failure gives the ordinary single batch: what <see cref="DecodeAsync(float[],DateTime,string?,CancellationToken)"/> would
    /// have returned goes to the callback, and the return value is empty.
    /// </para>
    /// <para>
    /// Callable from a test or replay harness with no daemon pump (a lambda that records the batch is enough).
    /// <see cref="IModeDecoder.DecodeAsync"/> is unchanged; this is an additional entry on the concrete type.
    /// </para>
    /// </summary>
    /// <param name="pcm">15 s x 12 000 Hz mono PCM samples.</param>
    /// <param name="cycleStart">UTC instant the capture window began accumulating.</param>
    /// <param name="currentBand">The session's current band, or <c>null</c>.</param>
    /// <param name="publishFirstBatch">Publishes batch 1. Awaited before the next stage begins.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Batch 2 (may be empty).</returns>
    public async Task<IReadOnlyList<DecodeResult>> DecodeTwoStageAsync(
        float[]                                   pcm,
        DateTime                                  cycleStart,
        string?                                   currentBand,
        Func<IReadOnlyList<DecodeResult>, Task>   publishFirstBatch,
        CancellationToken                         ct = default)
    {
        ArgumentNullException.ThrowIfNull(publishFirstBatch);

        bool published = false;
        async Task MarkAndPublish(IReadOnlyList<DecodeResult> batch1)
        {
            published = true;
            await publishFirstBatch(batch1).ConfigureAwait(false);
        }

        var second = await DecodeCoreAsync(pcm, cycleStart, currentBand, MarkAndPublish, ct).ConfigureAwait(false);

        if (!published)
        {
            // Single-batch outcome (flag OFF, silent cycle, native AV, ...): what the core returned IS the cycle.
            await publishFirstBatch(second).ConfigureAwait(false);
            return [];
        }
        return second;
    }

    /// <summary>
    /// The staged decode with <b>every batch delivered through a callback</b>, so each batch leaves as soon as it exists (the lean engine's batches: <b>1</b> = round 0,
    /// delivered exactly once, always (an empty batch 1 is a real cycle); <b>2</b> = rounds 1 to 3, only when non-empty; <b>3</b> = the cross-cycle stage's detections and
    /// <b>4</b> = the one more round that follows it, each only when non-empty and under its own number). See <see cref="DecodeLeanAsync"/>.
    /// </summary>
    /// <param name="pcm">15 s x 12 000 Hz mono PCM samples.</param>
    /// <param name="cycleStart">UTC instant the capture window began accumulating.</param>
    /// <param name="currentBand">The session's current band, or <c>null</c>.</param>
    /// <param name="publishBatch">Called with the batch number (1 to 5; 5 holds only ordered-statistics rows and comes last) and the batch. Awaited before the next stage begins.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task DecodeStagedAsync(
        float[]                                              pcm,
        DateTime                                             cycleStart,
        string?                                              currentBand,
        Func<int, IReadOnlyList<DecodeResult>, Task>         publishBatch,
        CancellationToken                                    ct = default)
    {
        ArgumentNullException.ThrowIfNull(publishBatch);

        bool published = false;
        async Task MarkAndPublish(IReadOnlyList<DecodeResult> batch1)
        {
            published = true;
            await publishBatch(1, batch1).ConfigureAwait(false);
        }

        var rest = await DecodeCoreAsync(
            pcm, cycleStart, currentBand, MarkAndPublish, ct,
            onSecondBatch: batch2 => publishBatch(2, batch2),
            onXcBatch: (number, batchX) => publishBatch(number, batchX)).ConfigureAwait(false);

        if (!published)
        {
            // Single-batch outcome (flag OFF, silent cycle, native AV, ...): what the core returned IS the cycle.
            await publishBatch(1, rest).ConfigureAwait(false);
            return;
        }
        // Two-stage with no staged callbacks consumed (Normal): the return value is batch 2.
        if (rest.Count > 0) await publishBatch(2, rest).ConfigureAwait(false);
    }

    /// <summary>
    /// The decode itself (REMOVE-CLASSIC: the lean engine is the decoder). <paramref name="onFirstBatch"/> <c>null</c> = the single-batch behaviour of
    /// <see cref="DecodeAsync(float[],DateTime,string?,CancellationToken)"/>: every result is one returned list. Non-null = staged: batch 1 goes to the callback,
    /// later batches to <paramref name="onSecondBatch"/> / <paramref name="onXcBatch"/> when they are given, otherwise batch 2 is the return value.
    /// </summary>
    private async Task<IReadOnlyList<DecodeResult>> DecodeCoreAsync(
        float[]                                    pcm,
        DateTime                                   cycleStart,
        string?                                    currentBand,
        Func<IReadOnlyList<DecodeResult>, Task>?   onFirstBatch,
        CancellationToken                          ct,
        Func<IReadOnlyList<DecodeResult>, Task>?   onSecondBatch = null,
        Func<int, IReadOnlyList<DecodeResult>, Task>? onXcBatch = null)
    {
        // ── R2: Pre-condition guard ──────────────────────────────────────────
        // Declared async so that this throw surfaces as a faulted Task rather than
        // propagating synchronously to callers expecting Task-based exception semantics.
        if (pcm.Length != ExpectedSampleCount)
            throw new ArgumentException(
                $"PCM buffer must be exactly {ExpectedSampleCount} samples (15 s × 12 000 Hz). Got {pcm.Length}.",
                nameof(pcm));

        ct.ThrowIfCancellationRequested();

        _withheld = [];   // PATH-LOG: what a cycle withheld is that cycle's alone, a silent or failed one included

        // ── Silence guard ────────────────────────────────────────────────────
        // Skip cycles where the signal is below the noise floor.  This also
        // prevents the all-zero codeword from being accepted as a valid message.
        float rms = ComputeRms(pcm);
        if (rms < SilenceRmsThreshold)
        {
            _logger?.LogInformation(
                "Cycle skipped — RMS {Rms:E3} is below silence guard (threshold {Threshold:E3}).",
                rms, SilenceRmsThreshold);
            return [];
        }

        // ── R3: Use caller-supplied cycle-start timestamp ────────────────────
        // cycleStart comes from CycleFramer, which records it when the window
        // begins accumulating — not when the decoder is eventually invoked.
        // This avoids the wall-clock race where scheduler delay causes
        // AlignToCycleStart to snap to the start of the *next* cycle.
        string timeStr = cycleStart.ToString("HH:mm:ss");

        return await DecodeLeanAsync(pcm, cycleStart, timeStr, currentBand, ct, onFirstBatch, onSecondBatch, onXcBatch).ConfigureAwait(false);
    }

    /// <summary>PATH-LOG (FR-183): the ordered-statistics rows the last decode withheld, until <see cref="TakeWithheld"/> takes them. One decode at a time.</summary>
    private List<WithheldDecode> _withheld = [];

    /// <summary>
    /// PATH-LOG (FR-183): the rows the last full-window decode withheld (hidden or gated), as numbers only, and forgets them. They are on no result list, batch
    /// or feed. The caller takes them before the next decode starts.
    /// </summary>
    internal IReadOnlyList<WithheldDecode> TakeWithheld()
    {
        var taken = _withheld;
        _withheld = [];
        return taken;
    }

    /// <summary>PATH-LOG: the path a lean result came by, from its tier, its origin byte and the mapping's override.</summary>
    internal static DecodePath PathOf(byte tier, byte origin, int? pathOverride) => pathOverride == PathTemplate ? DecodePath.Template : tier switch
    {
        LeanTier.A    => origin == LeanOrigin.StartCut ? DecodePath.StartCut : DecodePath.A,
        LeanTier.B    => DecodePath.B,
        LeanTier.CqAp => DecodePath.CqAp,
        LeanTier.Qso  => DecodePath.QsoAp,
        LeanTier.Osd  => origin switch { LeanOrigin.OsdRescue => DecodePath.OsdRescue, LeanOrigin.OsdWeak => DecodePath.OsdWeak, LeanOrigin.OsdRescue3 => DecodePath.OsdRescue3, _ => DecodePath.Unknown },
        _             => DecodePath.Unknown,
    };

    /// <summary>XC-BUILD R7: the number of the template stage's own batch (after batches 1 to 5).</summary>
    internal const int TemplateBatch = 6;

    // XC-BUILD: the outcome tokens of the "Cross-cycle prior:" log line.
    internal const string XcOutcomeRan = "ran";
    internal const string XcOutcomeNoResidual = "skipped-no-residual";
    internal const string XcOutcomeFailed = "failed";

    /// <summary>R11 provenance tag of a decode the ordinary pass 0 / pass 1 produced.</summary>
    internal const int PathOrdinary = 0;

    /// <summary>R11 provenance tag of a decode the residual pass or the third pass produced.</summary>
    internal const int PathResidual = 1;

    /// <summary>R11 provenance tag of a decode the coherent-extraction fallback produced.</summary>
    internal const int PathFallback = 2;

    /// <summary>XC-BUILD R7 provenance tag of a decode the cross-cycle template stage produced (batch 6).</summary>
    internal const int PathTemplate = 3;

    /// <summary>
    /// COH-FALLBACK Stage 2: the native fallback run on a thread of its own. Contains every failure: a fault is logged and the cycle
    /// simply has no fallback decodes (batches 1, 2 and 3 as they would have been), never lost.
    /// </summary>
    // ── DR-2 step 2a: the lean engine's cycle ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The lean cycle's error code for a managed exception around the native call (the native codes are in <see cref="LeanCycleStats"/>).</summary>
    internal const int LeanErrManaged = -100;

    /// <summary>The lean engine's batch numbers (spec section 2.1): round 0, rounds 1 to 3, the cross-cycle stage's detections, and (XC-ROUND) the decodes of the one more round that follows the stage.</summary>
    internal const int LeanBatchRound0 = 1, LeanBatchRounds = 2, LeanBatchXc = 3, LeanBatchXcRound = 4;

    /// <summary>OSD-RESCUE (FR-175): the trailing batch of the cycle that holds only ordered-statistics rows; delivered only when non-empty.</summary>
    internal const int LeanBatchOsd = 5;

    /// <summary>
    /// DR-2 steps 2a to 2d: decodes one window with the lean engine: ONE native call (<c>ftz_decode_cycle</c>: spectrogram, candidates, tier A, tier B, CQ-AP, then up to
    /// three subtract-and-retry rounds), then the same publish pipeline as every classic batch (text de-duplication per cycle, <see cref="IsPlausibleMessage"/>, region and
    /// worked-before bycatch). Four batches: <b>1</b> = round 0, handed over by the native call itself right after round 0 is unpacked and published through
    /// <paramref name="onFirstBatch"/> WHILE the native call goes on with round 1 (the callback only copies; nothing in native waits on the consumer); <b>2</b> =
    /// rounds 1 to 3, through <paramref name="onSecondBatch"/> when non-empty; <b>3</b> = the cross-cycle stage's detections on the final residual the native call returns,
    /// through <paramref name="onThirdBatch"/> when non-empty; <b>4</b> (XC-ROUND) = the decodes of ONE more native round, run after the stage on the batch-3 detections (fitted and subtracted from the residual; only the patch windows around them are searched), through <paramref name="onThirdBatch"/> under number 4 when non-empty (skipped on Fast, with no batch-3 detection or with no residual). One text is published once per cycle across the batches. With no callbacks (the single-batch entry) every
    /// result is returned as one list. A native error is logged and whatever results the call had written are published (batch 1 is still delivered exactly once, empty or
    /// not); an exception around the call is logged and the cycle yields nothing; neither stops the next cycle (D3). 
    /// </summary>
    private async Task<IReadOnlyList<DecodeResult>> DecodeLeanAsync(
        float[] pcm, DateTime cycleStart, string timeStr, string? currentBand, CancellationToken ct,
        Func<IReadOnlyList<DecodeResult>, Task>? onFirstBatch,
        Func<IReadOnlyList<DecodeResult>, Task>? onSecondBatch,
        Func<int, IReadOnlyList<DecodeResult>, Task>? onThirdBatch)
    {
        var sw = BudgetClock.StartNew(_timeProvider);
        int threads = _leanThreads;
        bool cqAp = _cqApEnabled;   // read ONCE per cycle, like every classic flag
        // QSO-AP: the QSO services' AP constraints, ONE volatile read per cycle (as classic at the primary pass); it goes to the lean call and to this cycle's XC round. Null, or a
        // callsign that did not pack, means off.
        var qsoAp = _apConstraints;
        byte[]? qsoApMycall  = qsoAp is { MycallBits.Length: >= 4, HiscallBits.Length: >= 4 } ? qsoAp.MycallBits[..4] : null;
        byte[]? qsoApHiscall = qsoApMycall is not null ? qsoAp!.HiscallBits[..4] : null;
        var effort = (DecoderEffort)_effort;   // DR-2 step 2d: read ONCE per cycle
        // Step 2c: the residual rules read the same settings as the classic path, once per cycle, and act only in Both mode (as there).
        bool bothAudio       = _coherentFallbackAudio == CoherentFallbackAudio.Both;
        bool residualUngated = _coherentFallbackResidualUngated && bothAudio;
        bool residualCands   = _coherentFallbackResidualCandidates && bothAudio;
        bool primaryUngated  = _coherentFallbackPrimaryUngated && effort != DecoderEffort.Fast;   // T1-ROUND0: round 0 runs on the original audio in every mode; only fast has no tier B
        // Step 2d: the cross-cycle stage runs in a staged cycle that can carry its batch; every setting is read once per cycle, as in the classic path.
        bool staged        = onFirstBatch is not null;
        bool xcOn          = staged && onThirdBatch is not null && _crossCyclePrior;
        bool xcShadowOn    = xcOn && _crossCyclePriorShadow;
        double xcThreshold = xcOn ? Volatile.Read(ref _crossCyclePriorThreshold) : CrossCyclePriorThresholdDefault;
        double xcParityThreshold = xcOn ? Volatile.Read(ref _crossCyclePriorParityThreshold) : CrossCyclePriorParityThresholdDefault;
        bool xcVetoOn      = xcOn && _crossCycleColocationVeto;
        HashSet<string>? xcPublished = xcOn ? new HashSet<string>(StringComparer.Ordinal) : null;
        if (xcOn) _crossCycleStore.BeginCycle(cycleStart, currentBand);   // XC-BUILD R2: open this cycle's entry in the prior store

        // The same input conditioning as the primary pass today (input scaling is a closed arm): a normalised COPY, the caller's buffer is never mutated.
        float[] normalisedPcm = NormalisePcm(pcm, PcmNormalisationTargetRms);

        // The text de-duplication set is per CYCLE and spans the batches; the mapping below is the classic one (plausibility, region, worked-before, provenance tags).
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // OSD-RESCUE (FR-175): ordered-statistics rows are not mapped with their batch; they are gated after every other stage of the cycle and published last, so
        // that every other row is exactly what it is with the setting off. "heard" collects the cycle's ordinary published texts and is recorded only AFTER that gating.
        var heard = new List<string>();
        bool showUnconfirmed = _osdShowUnconfirmed;   // OSD-ACT: read once per cycle
        List<DecodeResult> MapLean(
            Ft8NativeResult[] results, byte[] tiers, int lo, int hi, int xcBatch, int? pathOverride = null, bool crossCycle = false,
            byte[]? origins = null, byte[]? rounds = null)
        {
            var mapped = new List<DecodeResult>(Math.Max(0, hi - lo));
            for (int ri = lo; ri < hi; ri++)
            {
                Ft8NativeResult nr = results[ri];
                byte tier = ri < tiers.Length ? tiers[ri] : LeanTier.A;
                if (tier == LeanTier.Osd) continue;
                var row = MapLeanRow(nr, tier, seen, timeStr, currentBand, pathOverride);
                if (row is null) continue;
                row = row with
                {
                    DecodedBy   = PathOf(tier, ByteAt(origins, ri), pathOverride),
                    DecodeRound = pathOverride == PathTemplate ? null : ByteAt(rounds, ri),
                };

                if (!crossCycle) heard.Add(row.Message);   // OSD-SEEN: neither ordered-statistics nor cross-cycle rows vouch

                // XC-BUILD R2: a message PUBLISHED in batch 1 or 2 goes into the prior store (xcBatch 0, the stage's own batch, never does: no chaining).
                if (xcBatch > 0 && xcPublished is not null)
                {
                    xcPublished.Add(row.Message);
                    _crossCycleStore.Record(new CrossCyclePriorStore.Prior(row.Message, nr.FreqHz, nr.Dt, xcBatch));
                }

                mapped.Add(row);
            }
            return mapped;
        }

        // PATH-LOG (FR-183): a withheld row's numbers, and only its numbers, on their own route out.
        void Withhold(in Ft8NativeResult nr, DecodePath path, DecodeWithheldReason reason, int round)
            => _withheld.Add(new WithheldDecode(timeStr, nr.Snr, Math.Round(nr.Dt, 1), nr.FreqHz, path, round, reason));

        // The cycle's wall-clock budget, as the classic staged decode has it: 13 s less the publish reserve. Tier B and CQ-AP stop between candidates when it is spent,
        // and no subtract-and-retry round starts with less than its reserve left.
        int budgetMs = (int)Math.Max(0, (SubtractionCycleBudget - CoherentFallbackPublishReserve - sw.Elapsed).TotalMilliseconds);
        bool osdRescue = _osdRescue;   // read once: OSD-RESCUE3 is requested only with the rescue (FR-185)
        var request = new LeanCycleParams(
            threads, cqAp, budgetMs,
            Rounds: true, MaxRounds: effort == DecoderEffort.Fast ? 1 : 0,
            ResidualUngated: residualUngated, ResidualCandidates: residualCands,
            NoTierB: effort == DecoderEffort.Fast, WantResidual: xcOn, SkipFits: true,
            Thin: LeanThin, TimeOsr: LeanTimeOsr, FreqOsr: LeanFreqOsr,
            QsoApMycall: qsoApMycall, QsoApHiscall: qsoApHiscall, PrimaryUngated: primaryUngated, StartRetry: _startCutRetry, OsdRescue: osdRescue, OsdRescueOrder3: osdRescue && _osdRescueOrder3, OsdWeak: _osdWeak,
            WantOrigin: true);

        // Batch 1 leaves from the native call's round-0 hand-off: the callback (on the native call's thread) only completes this source with a copy; THIS flow publishes.
        var round0 = new TaskCompletionSource<LeanRound0>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool batch1Delivered = false, batch2Delivered = false, batch3Delivered = false, batch4Delivered = false;
        int mappedTotal = 0;   // the decodes of the ordinary batches (the "decode(s) found" line)
        LeanCycleOutcome outcome;
        var native = Task.Run(() => _interop.DecodeLeanCycle(normalisedPcm, request, staged ? (Action<LeanRound0>)(r0 => round0.TrySetResult(r0)) : null), ct);
        if (staged)
        {
            try
            {
                await Task.WhenAny(round0.Task, native).ConfigureAwait(false);
                if (round0.Task.IsCompletedSuccessfully)
                {
                    var r0 = round0.Task.Result;
                    var batch1 = MapLean(r0.Results, r0.Tiers, 0, r0.Results.Length, xcBatch: LeanBatchRound0, origins: r0.Origins);
                    batch1Delivered = true;
                    mappedTotal += batch1.Count;
                    await onFirstBatch!(batch1).ConfigureAwait(false);
                }
            }
            catch
            {
                // A publisher (or mapping) failure propagates as in the classic path, but the native call is never left running unobserved: its task is awaited first,
                // whatever it did (its own failure is not what the caller is told about).
                try { await native.ConfigureAwait(false); } catch { /* observed; the publisher's exception is the one that propagates */ }
                throw;
            }
        }
        try
        {
            outcome = await native.ConfigureAwait(false);   // D5: only the native call is inside this try
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // D3: a failure of the native call (or of loading it) is a lost cycle, never a dead daemon. Batch 1 (if the hand-off never happened) is delivered empty below.
            _logger?.LogError(ex, "Cycle {Time}: lean decode failed ({Type}) - cycle skipped.", timeStr, ex.GetType().Name);
            outcome = new LeanCycleOutcome([], LeanCycleStats.None(LeanErrManaged));
        }

        var st = outcome.Stats;
        if (st.Error != LeanCycleStats.Ok)
            _logger?.LogWarning(
                "Cycle {Time}: lean native error {Error} - publishing the {Count} result(s) it had written, carrying on with the next cycle.",
                timeStr, st.Error, outcome.Results.Length);

        // Which results are round 0 (a prefix: the native call writes the rounds in order) and which are later.
        int round0Count = 0;
        while (round0Count < outcome.Results.Length && (round0Count >= outcome.Rounds.Length || outcome.Rounds[round0Count] == 0)) round0Count++;

        IReadOnlyList<DecodeResult> rest = [];
        if (staged)
        {
            // The hand-off never came (the cycle failed before round 0 was unpacked, or the callback failed): batch 1 is whatever the call returned, still exactly once.
            if (!batch1Delivered)
            {
                var batch1 = MapLean(outcome.Results, outcome.Tiers, 0, round0Count, xcBatch: LeanBatchRound0, origins: outcome.Origins, rounds: outcome.Rounds);
                batch1Delivered = true;
                mappedTotal += batch1.Count;
                await onFirstBatch!(batch1).ConfigureAwait(false);
            }
            var batch2 = MapLean(outcome.Results, outcome.Tiers, round0Count, outcome.Results.Length, xcBatch: LeanBatchRounds, origins: outcome.Origins, rounds: outcome.Rounds);
            mappedTotal += batch2.Count;
            if (batch2.Count > 0)
            {
                batch2Delivered = true;
                if (onSecondBatch is not null) await onSecondBatch(batch2).ConfigureAwait(false);
                else rest = batch2;                                      // the two-stage entry: batch 2 is the return value
            }
        }
        else
        {
            // The single-batch entry: every result, one list (what step 2b returned).
            var all = MapLean(outcome.Results, outcome.Tiers, 0, outcome.Results.Length, xcBatch: 0, origins: outcome.Origins, rounds: outcome.Rounds);
            rest = all;
            mappedTotal = all.Count;
        }

        // XC-BUILD (S4): the template stage on the final residual (the buffer as of the last subtraction made; none when nothing was subtracted: a counted, logged skip).
        string xcOutcome = "off";
        int xcDetected = 0;
        int xcQsoAttempts = 0, xcQsoDecodes = 0, xcQsoMismatch = 0;   // QSO-AP: the XC round's counts, added to the cycle's in the log line
        int xcFitEdge = 0;   // #328: the XC round's edge fits, added to the cycle's in the log line
        string xcRoundDetail = "";   // XC-ROUND: empty unless the round was attempted (so a cycle without it logs exactly what it did before)
        if (xcOn)
        {
            var ctx = new XcStageContext(
                timeStr, cycleStart, sw, xcPublished!, xcShadowOn, xcThreshold, xcParityThreshold, xcVetoOn, threads, LeanBatchXc,
                natives => MapLean(natives, [], 0, natives.Length, xcBatch: 0, pathOverride: PathTemplate, crossCycle: true),
                (number, batchX) => { batch3Delivered = true; return onThirdBatch!(number, batchX); });
            await RunCrossCycleStageSharedAsync(ctx, () => outcome.Residual, ct).ConfigureAwait(false);
            xcOutcome = ctx.OutcomeResult;
            xcDetected = ctx.PublishedResult;

            // XC-ROUND: after the stage, ONE more native round on the batch-3 detections that were published (the live ones; never the shadow's), on the residual the cycle returned.
            // Skipped on Fast, with no batch-3 detection, or with no residual. Its decodes are batch 4 (through the same mapping: text de-duplication across the whole cycle,
            // plausibility, region, worked-before), NOT stored in the prior store (no chaining, as batch 3: a batch-4 decode never becomes a template for a later cycle), delivered only when non-empty.
            if (effort != DecoderEffort.Fast && ctx.PublishedDetections.Count > 0 && outcome.Residual is not null)
            {
                int xcBudgetMs = (int)Math.Max(0, (SubtractionCycleBudget - CoherentFallbackPublishReserve - sw.Elapsed).TotalMilliseconds);
                var xcRequest = request with { WantResidual = false, BudgetMs = xcBudgetMs, OsdRescue = false, OsdRescueOrder3 = false, OsdWeak = false, WantOrigin = false };
                float[] xcResidual = outcome.Residual;
                IReadOnlyList<LeanXcDetection> xcDetections = ctx.PublishedDetections;
                LeanCycleOutcome xr;
                try
                {
                    xr = await Task.Run(() => _interop.DecodeLeanXcRound(normalisedPcm, xcRequest, xcResidual, xcDetections), ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // A failure of the round is a lost batch 4, never a lost cycle: batches 1 to 3 are already out.
                    _logger?.LogError(ex, "Cycle {Time}: lean XC round failed ({Type}) - no batch 4 this cycle.", timeStr, ex.GetType().Name);
                    xr = new LeanCycleOutcome([], LeanCycleStats.None(LeanErrManaged));
                }
                var batch4 = MapLean(xr.Results, xr.Tiers, 0, xr.Results.Length, xcBatch: 0, crossCycle: true, rounds: xr.Rounds);   // xcBatch 0: never stored in the prior store (no chaining, as batch 3)
                mappedTotal += batch4.Count;
                if (batch4.Count > 0)
                {
                    batch4Delivered = true;
                    await onThirdBatch!(LeanBatchXcRound, batch4).ConfigureAwait(false);
                }
                xcRoundDetail = FormatLeanXcRound(xr.Stats, xcDetections.Count, batch4.Count);
                xcQsoAttempts = xr.Stats.QsoApAttempts; xcQsoDecodes = xr.Stats.QsoApDecodes; xcQsoMismatch = xr.Stats.QsoApMismatch;
                xcFitEdge = xr.Stats.S3FitEdge;
            }
        }
        // OSD-RESCUE (FR-172, FR-175): now that every other stage has published, gate the ordered-statistics rows (round-0 rows native returned and did nothing else with).
        // A text any other tier published in the cycle is not published again; a refused row is remembered nowhere; an OSD row is never a prior and never "heard".
        // OSD-ACT (FR-179, FR-180): of those past the gate, only a row that passes the live test is actionable; the rest are not published unless the operator asks to
        // see them, and then carry the mark. A row left out here leaves no trace: it is not mapped, so it is not in the cycle's texts either.
        int osdRows = 0, osdGatedOut = 0, osdActionable = 0, osdUnconfirmed = 0, osdQso = 0;
        var osdBatch = new List<DecodeResult>();
        for (int ri = 0; ri < outcome.Results.Length && ri < outcome.Tiers.Length; ri++)
        {
            if (outcome.Tiers[ri] != LeanTier.Osd) continue;
            string msg = outcome.Results[ri].Message.TrimEnd();
            if (seen.Contains(msg)) continue;
            // FR-182: a row addressed to us from the partner of the QSO in progress skips the heard-earlier gate and is actionable whatever the live test says: the
            // engagement is the evidence for both calls (our own is never heard, since we do not decode ourselves). The plausibility filter still applies.
            bool inQso = IsFromEngagedPartner(msg, qsoAp);
            var path = PathOf(LeanTier.Osd, ByteAt(outcome.Origins, ri), pathOverride: null);
            if ((!inQso && !_osdSeen.Passes(msg, cycleStart)) || !IsPlausibleMessage(msg, _grammarStore))
            {
                osdGatedOut++;
                Withhold(outcome.Results[ri], path, DecodeWithheldReason.Gated, ByteAt(outcome.Rounds, ri));
                continue;
            }
            bool actionable = inQso || _osdAct.IsActionable(msg, cycleStart);
            if (!actionable && !showUnconfirmed)
            {
                osdUnconfirmed++;
                Withhold(outcome.Results[ri], path, DecodeWithheldReason.Hidden, ByteAt(outcome.Rounds, ri));
                continue;
            }
            var row = MapLeanRow(outcome.Results[ri], LeanTier.Osd, seen, timeStr, currentBand, pathOverride: null);
            if (row is null) continue;
            osdRows++;
            if (actionable) osdActionable++; else osdUnconfirmed++;
            if (inQso) osdQso++;
            osdBatch.Add(row with
            {
                OsdActionable = actionable, OsdUnconfirmed = !actionable, OsdInQso = inQso,
                DecodedBy = path, DecodeRound = ByteAt(outcome.Rounds, ri),
            });
        }
        _osdSeen.Record(heard, cycleStart);   // after the gating: a call heard this cycle must not hide that it was also heard before
        _osdAct.Record(heard, cycleStart);    // likewise: a row is judged on earlier cycles only
        if (osdBatch.Count > 0)
        {
            mappedTotal += osdBatch.Count;
            if (staged && onThirdBatch is not null) await onThirdBatch(LeanBatchOsd, osdBatch).ConfigureAwait(false);
            else rest = [.. rest, .. osdBatch];
        }
        sw.Stop();

        // HK-037 / NFR-021: the line carries counts and times only, never message text or a callsign.
        // OSD-RESCUE / OSD-WEAK (FR-174, FR-177): the block is present only when either step was asked for (with both off the line is unchanged). attempts= / crc= after
        // "osd" are the rescue's (0 when only OSD-WEAK is on); published= / osd_gated_out= count the rows of BOTH steps, which share the tier and the gate.
        var osdInvariant = System.Globalization.CultureInfo.InvariantCulture;
        string osdCounts = !(request.OsdRescue || request.OsdWeak) ? ""
            : $" osd attempts={st.OsdAttempts} crc={st.OsdCrcValid} published={osdRows} osd_gated_out={osdGatedOut} osd_act={osdActionable} osd_unconfirmed={osdUnconfirmed} osd_qso={osdQso}"
              + (request.OsdWeak ? $" osdw attempts={st.OsdWeakAttempts} crc={st.OsdWeakCrcValid}" : "");
        string osdCpu = (request.OsdRescue ? string.Create(osdInvariant, $" osd={st.OsdCpuUs / 1000.0:F1}") : "")
            + (request.OsdWeak ? string.Create(osdInvariant, $" osdw={st.OsdWeakCpuUs / 1000.0:F1}") : "");
        _logger?.LogInformation(
            "Cycle {Time}: lean: candidates={Candidates} tierA={TierA} results={Results} threads={Threads} abandoned={Abandoned} error={Error}{StartRetry} " +
            "tierB: eligible={BEligible} attempted={BAttempted} crc={BCrc} f1b={BF1b} gated={BGated} published={BPublished} edge={BEdge} skipped={BSkipped} " +
            "cqAp: attempts={CqAttempts} decodes={CqDecodes}{QsoAp}{Osd} " +
            "wall_ms spectrogram={SpecWall:F1} candidates={CandWall:F1} tierA={TierAWall:F1} tierB={TierBWall:F1} cqAp={CqWall:F1} unpack={UnpackWall:F1} total={TotalWall:F1} " +
            "cpu_ms spectrogram={SpecCpu:F1} candidates={CandCpu:F1} tierA={TierACpu:F1} tierB={TierBCpu:F1} cqAp={CqCpu:F1} unpack={UnpackCpu:F1}{OsdCpu} total={TotalCpu:F1} " +
            "s3: rounds={RoundsRun} ungated={Ungated} fitSkipped={S3Skipped} wall_ms={S3Wall:F1} cpu_ms={S3Cpu:F1} fitCpu_ms={S3Fit:F1} searchCpu_ms={S3Search:F1} decodeCpu_ms={S3Decode:F1} otherCpu_ms={S3Other:F1}{RoundDetail} " +
            "effort={Effort} batches: b1={B1} b2={B2} b3={B3} xc={XcOutcome} xcDetected={XcDetected}{XcRound} fit_edge={FitEdge}.",
            timeStr, st.Candidates, st.TierADecodes, st.Results, st.Threads, st.Abandoned ? 1 : 0, st.Error,
            // START-CUT (FR-169): present only on a cycle that asked for the retry (a flag-off cycle's line is unchanged).
            request.StartRetry ? $" startRetry={st.StartRetryDecodes}" : "",
            st.TierBEligible, st.TierBAttempted, st.TierBCrcValid, st.TierBF1b, st.TierBGated, st.TierBPublished, st.TierBEdge, st.TierBSkipped,
            st.CqApAttempts, st.CqApDecodes,
            // QSO-AP: present only on a cycle where AP was armed (an unarmed cycle's line is unchanged); counts, never a callsign (HK-037 / NFR-021).
            request.QsoAp ? $" qso-ap attempts={st.QsoApAttempts + xcQsoAttempts} decodes={st.QsoApDecodes + xcQsoDecodes} mismatch={st.QsoApMismatch + xcQsoMismatch}" : "",
            osdCounts,
            st.SpectrogramWallUs / 1000.0, st.CandidatesWallUs / 1000.0, st.TierAWallUs / 1000.0, st.TierBWallUs / 1000.0, st.CqApWallUs / 1000.0, st.UnpackWallUs / 1000.0, st.TotalWallUs / 1000.0,
            st.SpectrogramCpuUs / 1000.0, st.CandidatesCpuUs / 1000.0, st.TierACpuUs / 1000.0, st.TierBCpuUs / 1000.0, st.CqApCpuUs / 1000.0, st.UnpackCpuUs / 1000.0,
            osdCpu,
            st.TotalCpuUs / 1000.0,
            st.RoundsRun, st.Ungated, st.S3FitSkipped, st.S3WallUs / 1000.0, st.S3CpuUs / 1000.0, st.S3FitCpuUs / 1000.0, st.S3SearchCpuUs / 1000.0, st.S3DecodeCpuUs / 1000.0, st.S3OtherCpuUs / 1000.0,
            FormatLeanRounds(st),
            effort == DecoderEffort.Fast ? DecoderEffortNames.Fast : DecoderEffortNames.Normal,
            batch1Delivered ? 1 : 0, batch2Delivered ? 1 : 0, batch3Delivered ? 1 : 0, xcOutcome, xcDetected,
            xcRoundDetail.Length == 0 ? "" : $" b4={(batch4Delivered ? 1 : 0)}{xcRoundDetail}",
            st.S3FitEdge + xcFitEdge);   // #328: edge fits over the residual rounds and the cross-cycle round

        // The ordinary cycle line, so the log parsers that read it keep working for a lean cycle too (the count is every decode of the cycle, all batches).
        _logger?.LogInformation(
            "Cycle {Time}: {Count} decode(s) found, elapsed={Elapsed} ms.",
            timeStr, mappedTotal, sw.ElapsedMilliseconds);
        return rest;
    }

    /// <summary>
    /// OSD-ACT (FR-182): whether <paramref name="message"/> is addressed to us from the partner of the QSO in progress: two readable call fields, the first our call and the
    /// second the partner's, compared as the packed 28-bit values the QSO services armed the decoder with. The services arm them only while engaged with a partner and
    /// clear them on every return to idle, so a bare CQ has none; <c>null</c> (idle, calling CQ, or a call that does not pack) means no.
    /// </summary>
    internal static bool IsFromEngagedPartner(string message, Ft8ApConstraints? engaged)
    {
        if (engaged is not { MycallBits.Length: >= 4, HiscallBits.Length: >= 4 }) return false;
        var (calls, hashed) = OsdSeenGate.Fields(message);
        if (hashed || calls.Count != 2) return false;
        return Packs(calls[0], engaged.MycallBits) && Packs(calls[1], engaged.HiscallBits);

        static bool Packs(string call, byte[] bits)
        {
            byte[] packed = Ft8CallsignPacker.Pack28(call);
            return packed.Length >= 4 && packed.AsSpan(0, 4).SequenceEqual(bits.AsSpan(0, 4));
        }
    }

    /// <summary>PATH-LOG: the tag at <paramref name="index"/>, or 0 where the array is absent or shorter (no origin; round 0).</summary>
    private static byte ByteAt(byte[]? tags, int index) => tags is not null && index < tags.Length ? tags[index] : (byte)0;

    /// <summary>
    /// One native lean result as a published row, or <c>null</c> when this cycle has already seen its text (<paramref name="seen"/>, one text once per
    /// cycle) or the plausibility filter rejects it. Used by the full-window cycle and by the partial pass, so both map by the same rules.
    /// </summary>
    private DecodeResult? MapLeanRow(
        Ft8NativeResult nr, byte tier, HashSet<string> seen, string timeStr, string? currentBand, int? pathOverride)
    {
        string msg = nr.Message.TrimEnd();                       // D-005: the native buffer is padded with spaces
        if (!seen.Add(msg)) return null;                         // one text, once per cycle (across the batches)
        if (!IsPlausibleMessage(msg, _grammarStore))
        {
            _logger?.LogDebug("Cycle {Time}: filtered implausible message '{Message}' (false-positive guard).", timeStr, msg);
            return null;
        }

        RegionInfo? region = null;
        if (_regionStore is not null)
        {
            try
            {
                var primaryToken = ExtractPrimaryCallsignToken(msg, _grammarStore);
                if (primaryToken is not null) region = _regionStore.TryGetRegion(primaryToken);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Cycle {Time}: region resolution failed for message '{Message}' - defaulting to Unknown.", timeStr, msg);
                region = null;
            }
        }

        WorkedBeforeInfo? workedBefore = null;
        if (_workedBeforeIndex is not null)
        {
            try
            {
                var primaryToken = ExtractPrimaryCallsignToken(msg, _grammarStore);
                if (primaryToken is not null) workedBefore = _workedBeforeIndex.Resolve(primaryToken, currentBand);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Cycle {Time}: worked-before resolution failed for message '{Message}' - defaulting to not-worked-before.", timeStr, msg);
                workedBefore = null;
            }
        }

        return new DecodeResult(
            Time:         timeStr,
            Snr:          nr.Snr,
            Dt:           Math.Round(nr.Dt, 1),
            FreqHz:       nr.FreqHz,
            Message:      msg,
            Region:       region,
            WorkedBefore: workedBefore,
            Band:         currentBand)
        {
            Path   = pathOverride ?? (tier == LeanTier.B ? PathFallback : PathOrdinary),   // the provenance tags the classic path gives the same kinds of row
            ApKind = LeanTier.ToApKind(tier),
            OsdRescued = tier == LeanTier.Osd
        };
    }

    // ── The partial pass (decodes-before-slot-end, FR-131) ────────────────────

    /// <summary>
    /// One lean round 0 on the audio captured so far, before the slot ends: no subtract-and-retry round, no residual, no cross-cycle stage and no extra
    /// round. The cycle's effort, CQ-AP and QSO-AP settings are read once. The input is normalised by the level of the CAPTURED samples only and
    /// zero-filled afterwards, so the real audio enters at the level the full window gives it. The native process-global decode state (callsign table and
    /// counters) is saved before the call and restored after it, even when it throws, so the full-window decode of the same cycle starts from the state
    /// it would have had without this call. Nothing else is written: no cross-cycle store, no <c>lean:</c> log line, no instance field.
    /// </summary>
    /// <remarks>
    /// The caller holds the decode gate (no other native decode runs between the save and the restore). The native budget bounds tier B and CQ-AP;
    /// it does not bound tier A.
    /// </remarks>
    /// <param name="pcm">180 000 samples: the first <paramref name="capturedSamples"/> are audio, the rest zero.</param>
    /// <param name="capturedSamples">How many samples are captured audio.</param>
    /// <param name="cycleStart">UTC start of the window.</param>
    /// <param name="currentBand">The session's current band, or <c>null</c>.</param>
    /// <param name="budgetMs">The native wall-clock budget.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<PartialDecodeResult> DecodePartialAsync(
        float[] pcm, int capturedSamples, DateTime cycleStart, string? currentBand, int budgetMs, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        if (pcm.Length != ExpectedSampleCount)
            throw new ArgumentException($"PCM buffer must be exactly {ExpectedSampleCount} samples. Got {pcm.Length}.", nameof(pcm));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capturedSamples);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capturedSamples, ExpectedSampleCount);
        ct.ThrowIfCancellationRequested();

        float[] captured = pcm[..capturedSamples];
        if (ComputeRms(captured) < SilenceRmsThreshold) return new PartialDecodeResult([], 0, Failed: false);   // the silence guard, on the captured audio

        var qsoAp = _apConstraints;
        byte[]? qsoApMycall  = qsoAp is { MycallBits.Length: >= 4, HiscallBits.Length: >= 4 } ? qsoAp.MycallBits[..4] : null;
        byte[]? qsoApHiscall = qsoApMycall is not null ? qsoAp!.HiscallBits[..4] : null;
        var effort = (DecoderEffort)_effort;
        bool bothAudio = _coherentFallbackAudio == CoherentFallbackAudio.Both;

        var input = new float[ExpectedSampleCount];
        NormalisePcm(captured, PcmNormalisationTargetRms).CopyTo(input, 0);

        var request = new LeanCycleParams(
            _leanThreads, _cqApEnabled, Math.Max(0, budgetMs),
            Rounds: false,
            ResidualUngated: _coherentFallbackResidualUngated && bothAudio, ResidualCandidates: _coherentFallbackResidualCandidates && bothAudio,
            NoTierB: effort == DecoderEffort.Fast, WantResidual: false, SkipFits: true,
            Thin: LeanThin, TimeOsr: LeanTimeOsr, FreqOsr: LeanFreqOsr,
            QsoApMycall: qsoApMycall, QsoApHiscall: qsoApHiscall, PrimaryUngated: _coherentFallbackPrimaryUngated && effort != DecoderEffort.Fast,
            StartRetry: _startCutRetry, WantOrigin: true);

        // Save, decode and restore on one flow; the restore runs whatever the decode did.
        LeanCycleOutcome outcome = await Task.Run(() =>
        {
            var state = new byte[_interop.HashStateSize()];
            _interop.HashStateSave(state);
            try { return _interop.DecodeLeanCycle(input, request); }
            finally { _interop.HashStateRestore(state); }
        }, ct).ConfigureAwait(false);

        string timeStr = cycleStart.ToString("HH:mm:ss");
        var st = outcome.Stats;
        if (st.Error != LeanCycleStats.Ok)
            _logger?.LogWarning("Cycle {Time}: partial pass native error {Error} - publishing the {Count} result(s) it had written.",
                timeStr, st.Error, outcome.Results.Length);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<DecodeResult>(outcome.Results.Length);
        for (int i = 0; i < outcome.Results.Length; i++)
        {
            byte tier = i < outcome.Tiers.Length ? outcome.Tiers[i] : LeanTier.A;
            var row = MapLeanRow(outcome.Results[i], tier, seen, timeStr, currentBand, pathOverride: null);
            if (row is not null) rows.Add(row with { DecodedBy = PathOf(tier, ByteAt(outcome.Origins, i), pathOverride: null), PartialPass = true });
        }
        return new PartialDecodeResult(rows, st.TotalCpuUs / 1000.0, Failed: st.Error != LeanCycleStats.Ok);
    }

    /// <summary>
    /// XC-BUILD / DR-2 step 2d: everything the cross-cycle template stage needs from the cycle that runs it. The classic staged decode and the lean engine build one
    /// each and call <see cref="RunCrossCycleStageSharedAsync"/>: one body, two callers.
    /// </summary>
    /// <param name="TimeStr">The cycle's time as the log lines write it.</param>
    /// <param name="CycleStart">The cycle's start (the probe records carry it).</param>
    /// <param name="Sw">The cycle's budget clock (the stage's start and stop are measured on it).</param>
    /// <param name="Published">The texts this cycle published in its ordinary batches (R3's first exclusion).</param>
    /// <param name="ShadowOn">Whether the shadow null runs.</param>
    /// <param name="Threshold">The detection threshold, read once per cycle.</param>
    /// <param name="ParityThreshold">The parity threshold, read once per cycle.</param>
    /// <param name="VetoOn">Whether the co-location veto is on.</param>
    /// <param name="Workers">The detector's worker count.</param>
    /// <param name="BatchNumber">The number the stage's batch is published and logged under (6 for classic, 3 for lean).</param>
    /// <param name="Map">Maps the detections like any other batch (same text de-duplication and plausibility filter; never enters the prior store).</param>
    /// <param name="Publish">Hands a batch to the caller.</param>
    private sealed record XcStageContext(
        string TimeStr, DateTime CycleStart, BudgetClock Sw, HashSet<string> Published, bool ShadowOn, double Threshold, double ParityThreshold, bool VetoOn,
        int Workers, int BatchNumber, Func<Ft8NativeResult[], List<DecodeResult>> Map, Func<int, IReadOnlyList<DecodeResult>, Task> Publish)
    {
        /// <summary>Set by the stage when it ends: its outcome token (ran, skipped-no-residual, failed).</summary>
        public string OutcomeResult { get; set; } = XcOutcomeRan;

        /// <summary>Set by the stage when it ends: the detections it published.</summary>
        public int PublishedResult { get; set; }

        /// <summary>
        /// XC-ROUND: the detections the stage PUBLISHED (those that survived the mapping), each with its published frequency and dt and its 79 template tones, in the stage's
        /// order. The lean cycle fits and subtracts exactly these. Live detections only: the shadow stage never contributes.
        /// </summary>
        public List<LeanXcDetection> PublishedDetections { get; } = [];
    }

    /// <summary>
    /// The cross-cycle template stage (XC-BUILD spec R3 to R10, R13). Tests the messages published 30, 60 and 90 s earlier (the store's live priors, nearest first) as known
    /// 79-tone templates on the residual buffer <paramref name="residualProvider"/> returns (<c>null</c> = none: a counted, logged skip), publishes detections as one batch
    /// only when non-empty, then, under the shadow flag, runs the SAME detector, window and threshold on the opposite-parity priors: counted and logged, never published,
    /// never stored. The buffer is read only. Native code is entered only for the encoder, one text at a time on this thread; the detector is managed and runs on up to
    /// <see cref="XcStageContext.Workers"/> workers.
    /// </summary>
    private async Task RunCrossCycleStageSharedAsync(XcStageContext c, Func<float[]?> residualProvider, CancellationToken ct)
    {
        double startMs = c.Sw.Elapsed.TotalMilliseconds;
        string outcome = XcOutcomeRan;
        var liveCandidates = _crossCycleStore.Candidates(shadow: false);
        var shadowCandidates = c.ShadowOn ? _crossCycleStore.Candidates(shadow: true) : [];
        var exLive = default(CrossCycleTemplateStage.Exclusions);
        var exShadow = default(CrossCycleTemplateStage.Exclusions);
        int testedLive = 0, testedShadow = 0, detectedLive = 0, detectedShadow = 0, abandonedLive = 0, abandonedShadow = 0, publishedCount = 0;
        int parityRejectedLive = 0, parityRejectedShadow = 0, vetoedLive = 0, vetoedShadow = 0;
        // R14: the cycle's batch 1 to 5 publishes (text, position in our own dt, batch), after all of them are out. The same list serves live and shadow.
        var cycleDecodes = _crossCycleStore.CurrentCycleDecodes();
        double publishMs = -1.0;
        try
        {
            float[]? residualPcm = residualProvider();
            if (residualPcm is null) { outcome = XcOutcomeNoResidual; return; }

            // R8: templates stop STARTING at the cycle budget less the publish reserve. The started ones finish and publish.
            TimeSpan stopStarting = SubtractionCycleBudget - CoherentFallbackPublishReserve;
            bool Expired() => c.Sw.Elapsed >= stopStarting;
            int workers = c.Workers;

            var liveTemplates = CrossCycleTemplateStage.BuildTemplates(liveCandidates, c.Published, _interop.EncodeMessage, out exLive);
            CrossCycleTemplateStage.RunResult? live = null;
            try
            {
                live = await Task.Run(
                    () => CrossCycleTemplateStage.Run(liveTemplates, residualPcm, c.Threshold, workers, Expired, ct, c.ParityThreshold, cycleDecodes, c.VetoOn), CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = XcOutcomeFailed;
                _logger?.LogWarning(ex, "Cycle {Time}: cross-cycle template stage failed - no batch 6 this cycle.", c.TimeStr);
            }

            if (live is not null)
            {
                testedLive = live.Tested; detectedLive = live.Detected; abandonedLive = live.Abandoned; parityRejectedLive = live.ParityRejected; vetoedLive = live.VetoRejected;
                ReportXcProbe(c, CrossCycleKind.Live, live);

                // R7: detections are mapped like any other batch (the same per-cycle text de-duplication and plausibility filter) and published as the stage's batch only if non-empty.
                // Frequency: the argmax rounded to the integer Hz the other fallback rows are published with (banker's rounding, as CohFallbackAudioSelector.PublishedFreqHz).
                // dt: the argmax's dt in the convention of the prior it was found around, i.e. the one the ordinary batches publish (the mapping rounds it to 0.1 s as for every batch).
                // SNR: CrossCycleTemplateDetector.CoherentSnrDb at the argmax, the managed form of native cf_snr_db that every fallback row's SNR comes from.
                var natives = new List<Ft8NativeResult>();
                for (int i = 0; i < live.Outcomes.Length; i++)
                {
                    var o = live.Outcomes[i];
                    if (!o.Detected) continue;
                    natives.Add(new Ft8NativeResult { FreqHz = (int)Math.Round(o.FreqHz), Dt = (float)o.Dt, Snr = o.Snr, Message = live.Templates[i].Text });
                }
                var batchX = natives.Count == 0 ? [] : c.Map(natives.ToArray());
                publishedCount = batchX.Count;
                if (batchX.Count > 0)
                {
                    var publishedTexts = new HashSet<string>(batchX.Select(d => d.Message), StringComparer.Ordinal);
                    for (int i = 0; i < live.Outcomes.Length; i++)
                    {
                        if (!live.Outcomes[i].Detected || !publishedTexts.Contains(live.Templates[i].Text.TrimEnd())) continue;
                        c.PublishedDetections.Add(new LeanXcDetection((float)(int)Math.Round(live.Outcomes[i].FreqHz), (float)live.Outcomes[i].Dt, live.Templates[i].Tones));
                    }
                }
                if (batchX.Count > 0)
                {
                    publishMs = c.Sw.Elapsed.TotalMilliseconds;
                    await c.Publish(c.BatchNumber, batchX).ConfigureAwait(false);
                }
            }

            // R9: the shadow null runs AFTER the live batch is out, so it can never delay a publish.
            if (c.ShadowOn && live is not null)
            {
                var shadowTemplates = CrossCycleTemplateStage.BuildTemplates(shadowCandidates, c.Published, _interop.EncodeMessage, out exShadow);
                try
                {
                    var shadow = await Task.Run(
                        () => CrossCycleTemplateStage.Run(shadowTemplates, residualPcm, c.Threshold, workers, Expired, ct, c.ParityThreshold, cycleDecodes, c.VetoOn), CancellationToken.None).ConfigureAwait(false);
                    testedShadow = shadow.Tested; detectedShadow = shadow.Detected; abandonedShadow = shadow.Abandoned; parityRejectedShadow = shadow.ParityRejected; vetoedShadow = shadow.VetoRejected;
                    ReportXcProbe(c, CrossCycleKind.Shadow, shadow);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger?.LogWarning(ex, "Cycle {Time}: cross-cycle shadow stage failed.", c.TimeStr);
                }
            }
        }
        finally
        {
            c.OutcomeResult = outcome;
            c.PublishedResult = publishedCount;
            // R10, HK-037, NFR-021: counts and numbers only, no text, no callsign. Written even when the caller's publish throws (batch6PublishMs then holds the attempt time).
            double endMs = c.Sw.Elapsed.TotalMilliseconds;
            _logger?.LogInformation(
                "Cross-cycle prior: outcome={Outcome}, priorsLive={PriorsLive}, priorsShadow={PriorsShadow}, excludedDecoded={ExcludedDecoded}, excludedHashed={ExcludedHashed}, " +
                "excludedRefused={ExcludedRefused}, shadowExcludedDecoded={ShadowExcludedDecoded}, shadowExcludedHashed={ShadowExcludedHashed}, shadowExcludedRefused={ShadowExcludedRefused}, " +
                "testedLive={TestedLive}, testedShadow={TestedShadow}, detected={Detected}, shadowDetected={ShadowDetected}, abandoned={Abandoned}, shadowAbandoned={ShadowAbandoned}, " +
                "vetoedColocated={VetoedColocated}, shadowVetoedColocated={ShadowVetoedColocated}, parityRejected={ParityRejected}, shadowParityRejected={ShadowParityRejected}, " +
                "veto={Veto}, parityThreshold={ParityThreshold}, " +
                "published={Published}, threshold={Threshold}, startMs={StartMs:F0}, stageMs={StageMs:F0}, endMs={EndMs:F0}, batch={Batch}, batch6PublishMs={PublishMs:F0}.",
                outcome, liveCandidates.Count, shadowCandidates.Count, exLive.AlreadyDecoded, exLive.Hashed, exLive.Refused, exShadow.AlreadyDecoded, exShadow.Hashed, exShadow.Refused,
                testedLive, testedShadow, detectedLive, detectedShadow, abandonedLive, abandonedShadow,
                vetoedLive, vetoedShadow, parityRejectedLive, parityRejectedShadow, c.VetoOn, c.ParityThreshold,
                publishedCount, c.Threshold, startMs, endMs - startMs, endMs, c.BatchNumber, publishMs);
        }
    }

    // R13: one record per TESTED template, on this thread, in test order. The sink may throw: that is logged and never costs the cycle a decode.
    private void ReportXcProbe(XcStageContext c, CrossCycleKind kind, CrossCycleTemplateStage.RunResult run)
    {
        var probe = _crossCycleProbe;
        if (probe is null) return;
        for (int i = 0; i < run.Outcomes.Length; i++)
        {
            var o = run.Outcomes[i];
            if (!o.Tested) continue;
            var t = run.Templates[i];
            try { probe.OnTemplateTested(new CrossCycleTestRecord(kind, o.SStar, t.AgeCycles, o.FreqHz - t.FreqHz, o.Dt - t.Dt, c.CycleStart, o.SP, t.FreqHz, t.Dt, t.Batch, o.Vetoed)); }
            catch (Exception ex) { _logger?.LogWarning(ex, "Cycle {Time}: the cross-cycle diagnostic sink threw - ignored.", c.TimeStr); }
        }
    }

    /// <summary>
    /// XC-ROUND: the log group of the one extra round, written only when it was attempted (counts and milliseconds only, HK-037):
    /// <c> xcRound[detections=.. fits=.. subtracted=.. fitNone=.. found=.. kept=.. tierA=.. results=.. decodes=.. error=.. abandoned=.. wall_ms sub=.. spec=.. search=.. decode=.. total=.. cpu_ms fit=.. sum=.. spec=.. search=.. decode=.. total=..]</c>.
    /// </summary>
    internal static string FormatLeanXcRound(LeanCycleStats st, int detections, int decodes)
    {
        var ic = System.Globalization.CultureInfo.InvariantCulture;
        LeanRoundStats x = st.Rounds.Length > 1 ? st.Rounds[1] : default;
        return string.Create(ic, $" xcRound[detections={detections} fits={x.Fits} subtracted={x.Subtracted} fitNone={x.FitNone} found={x.Found} kept={x.Kept} tierA={x.TierA} results={x.Results} decodes={decodes} error={st.Error} abandoned={(st.Abandoned ? 1 : 0)} " +
            $"wall_ms sub={x.SubWallUs / 1000.0:F1} spec={x.SpecWallUs / 1000.0:F1} search={x.SearchWallUs / 1000.0:F1} decode={x.DecodeWallUs / 1000.0:F1} total={st.TotalWallUs / 1000.0:F1} " +
            $"cpu_ms fit={x.FitCpuUs / 1000.0:F1} sum={x.SumCpuUs / 1000.0:F1} spec={x.SpecCpuUs / 1000.0:F1} search={x.SearchCpuUs / 1000.0:F1} decode={x.DecodeCpuUs / 1000.0:F1} total={st.TotalCpuUs / 1000.0:F1}]");
    }

    /// <summary>
    /// Step 2c: the per-round part of the <c>lean:</c> line, one group per round that started (counts and milliseconds only, HK-037):
    /// <c> r1[fits=.. subtracted=.. fitNone=.. found=.. kept=.. tierA=.. results=.. ungated=.. wall_ms sub=.. spec=.. search=.. decode=.. cpu_ms fit=.. sum=.. spec=.. search=.. decode=..]</c>.
    /// </summary>
    internal static string FormatLeanRounds(LeanCycleStats st)
    {
        var sb = new System.Text.StringBuilder();
        var ic = System.Globalization.CultureInfo.InvariantCulture;
        for (int r = 1; r < st.Rounds.Length; r++)
        {
            LeanRoundStats x = st.Rounds[r];
            if (x.Fits == 0 && x.FitSkipped == 0) continue;   // the round never started and skipped nothing
            sb.Append(ic, $" r{r}[fits={x.Fits} skipped={x.FitSkipped} subtracted={x.Subtracted} fitNone={x.FitNone} found={x.Found} kept={x.Kept} tierA={x.TierA} results={x.Results} ungated={x.Ungated} ")
              .Append(ic, $"wall_ms sub={x.SubWallUs / 1000.0:F1} spec={x.SpecWallUs / 1000.0:F1} search={x.SearchWallUs / 1000.0:F1} decode={x.DecodeWallUs / 1000.0:F1} ")
              .Append(ic, $"cpu_ms fit={x.FitCpuUs / 1000.0:F1} sum={x.SumCpuUs / 1000.0:F1} spec={x.SpecCpuUs / 1000.0:F1} search={x.SearchCpuUs / 1000.0:F1} decode={x.DecodeCpuUs / 1000.0:F1}]");
        }
        return sb.ToString();
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns a new float[] whose RMS equals <paramref name="targetRms"/>.
    /// If the input RMS is below <see cref="SilenceRmsThreshold"/> (effectively silent),
    /// the original array is returned unchanged to avoid divide-by-zero.
    /// The caller's <paramref name="pcm"/> array is never mutated.
    /// </summary>
    internal static float[] NormalisePcm(float[] pcm, float targetRms)
    {
        float srcRms = ComputeRms(pcm);
        if (srcRms < SilenceRmsThreshold)
            return pcm;          // silent buffer — return as-is; guard against ÷0

        float scale = targetRms / srcRms;
        var   result = new float[pcm.Length];
        for (int i = 0; i < pcm.Length; i++)
            result[i] = pcm[i] * scale;
        return result;
    }

    private static float ComputeRms(float[] pcm)
    {
        if (pcm.Length == 0) return 0f;
        double sum = 0.0;
        foreach (float s in pcm) sum += s * s;
        return (float)Math.Sqrt(sum / pcm.Length);
    }

    private static DateTime AlignToCycleStart(DateTime utc)
    {
        // FT8 cycles start at even 15-second boundaries (00, 15, 30, 45 seconds).
        int totalSeconds = utc.Second + utc.Minute * 60;
        int aligned      = (totalSeconds / 15) * 15;
        int deltaSeconds = totalSeconds - aligned;
        return utc.AddSeconds(-deltaSeconds).AddMilliseconds(-utc.Millisecond);
    }

    /// <summary>
    /// Returns <c>false</c> when <paramref name="text"/> looks like a false LDPC convergence —
    /// a blank/whitespace message, a raw hex dump (unrecognised message type), a message
    /// containing an oversized callsign token (D-009 OSD false-positive guard), or a
    /// Standard QSO message whose 15-bit grid/report field has an impossible bit value
    /// that slipped through CRC-14 by chance (≈ 1/16 384 per candidate; ~0.006% per cycle
    /// at 140 candidates).
    /// </summary>
    /// <remarks>
    /// <para>
    /// D9-R1 — blank/whitespace: empty or whitespace-only strings are rejected.  LDPC can
    /// converge to a valid codeword that maps to no printable message type; this guard
    /// prevents empty strings from reaching ALL.TXT and the UI.
    /// </para>
    /// <para>
    /// D9-R2 — hex dump: <c>ft8_lib</c> renders unrecognised message types as a raw
    /// uppercase hex string with no spaces.  Any single-token string ≥ 16 chars whose
    /// every character is an uppercase hex digit is rejected.
    /// </para>
    /// <para>
    /// D9-R3 — callsign shape grammar (<c>f-002-callsign-structure-region-lookup</c>):
    /// replaces the earlier length-only oversized-callsign guard with an ITU Radio
    /// Regulations Article 19 §19.68–19.69-derived structural check — see
    /// <see cref="IsCallsignShapeInvalid"/> for the full rule. Any callsign-position
    /// token whose shape or total length is invalid was not produced by valid callsign
    /// packing (Type 1) nor by a valid Type 4 literal-text field, and is therefore a
    /// false-positive OSD candidate.
    /// </para>
    /// <para>
    /// D9-R4 (existing) — Maidenhead grid / report validation on 3-token Standard QSO
    /// messages: grid letters must be in [A–R]; dB reports must match known-valid forms.
    /// All other message forms are accepted unconditionally.
    /// </para>
    /// <para>
    /// #226/#227/#228 (acceptance-only): a <c>PREFIX/CALL</c> token is shape-valid when its right
    /// half is the base callsign; <c>CQ &lt;modifier&gt; &lt;call&gt;</c> (1–4 letters or 3 digits,
    /// no grid) is plausible; <c>CALL CALL R GRID</c> is plausible.
    /// </para>
    /// </remarks>
    /// <param name="text">The candidate decode text.</param>
    /// <param name="grammarStore">
    /// Optional callsign shape-grammar store; falls back to
    /// <see cref="CallsignGrammarConfig.BuiltInDefault"/> when <c>null</c> (existing
    /// call sites that predate <c>f-002-callsign-structure-region-lookup</c> keep
    /// today's behaviour unchanged).
    /// </param>
    internal static bool IsPlausibleMessage(string? text, ICallsignGrammarStore? grammarStore = null)
    {
        if (text is null) return false;

        // ── D9-R1: Blank / whitespace ────────────────────────────────────────────
        // LDPC can converge to a codeword that produces no printable message type;
        // the resulting empty / whitespace-only string is always a false positive.
        if (string.IsNullOrWhiteSpace(text)) return false;

        // ── D9-R2: Hex dump (unrecognised message type) ──────────────────────────
        // ft8_lib renders unrecognised message types as a raw uppercase hex string
        // with no spaces.  Threshold of 16 chars gives generous headroom above the
        // longest valid unspaced callsign token (10 chars including /suffix).
        if (text.Length >= 16 && !text.Contains(' ') && IsAllUpperHex(text)) return false;

        // ── R5 Rule A: Single-token ───────────────────────────────────────────────
        // No valid FT8 decode is ever a single token.  This gate is ordered after D9-R2
        // so long hex-dump strings hit that rule first (behaviour unchanged); shorter
        // single-token garbage (e.g. a callsign-sized OSD hit with no spaces) is caught
        // here.
        if (!text.Contains(' ')) return false;

        // ── #225 (FR-149): the two contest forms the unpacker now renders ────────────────────
        // Type 0.1 (DXpedition) "<call> RR73; <call> <hash> <report>" and type 3 (ARRL RTTY
        // Roundup) "[TU; ]<call> <call> [R ]<RST> <serial>". They are recognised by SHAPE, ahead of
        // the token-count rules below (which would reject every one of them), and judged on their own
        // terms: a text that has the shape but a malformed field is rejected here, never handed on.
        // Every text this recognises was rejected before (4+ spaces, or a non-CQ 4-token form), so no
        // previously accepted text changes.
        switch (JudgeContestForm(text, grammarStore))
        {
            case ContestFormVerdict.Accept: return true;
            case ContestFormVerdict.Reject: return false;
        }

        // ── D9-R3: Oversized callsign token ──────────────────────────────────────
        // Applied to 2-token CQ/DE/QRZ messages (callsign is token 1) and 3-token
        // Standard QSO messages (tokens 0 and 1 are callsigns).
        // IndexOf avoids a second pass over the string after the spaces count below.
        {
            int firstSpace  = text.IndexOf(' ');
            int secondSpace = firstSpace  >= 0 ? text.IndexOf(' ', firstSpace  + 1) : -1;
            int thirdSpace  = secondSpace >= 0 ? text.IndexOf(' ', secondSpace + 1) : -1;

            if (firstSpace > 0 && secondSpace < 0)
            {
                // 2-token message: "TOKEN0 TOKEN1"
                // Check both tokens — the CQ/DE/QRZ restriction on token0 was too narrow;
                // patterns like "<...> M5E5B91HFHL" and "9ULLPTCDZH <...>" slipped through.
                // IsCallsignShapeInvalid already exempts hash references (<...) and short keywords.
                string token0 = text[..firstSpace];
                string token1 = text[(firstSpace + 1)..];
                if (IsCallsignShapeInvalid(token0, grammarStore) || IsCallsignShapeInvalid(token1, grammarStore))
                    return false;

                // R5 Rule C — CQ <hash>: "CQ <...>" is not a valid 2-token FT8 form.
                // In FT8, CQ messages always carry a real callsign (and optionally a grid);
                // a 2-token "CQ <hash>" is an OSD CRC-14 coincidence (D-009 Category C FP).
                if (token0.Equals("CQ", StringComparison.Ordinal) &&
                    token1.Length > 0 && token1[0] == '<')
                    return false;
            }
            else if (firstSpace > 0 && secondSpace > firstSpace
                     && thirdSpace < 0)
            {
                // Exactly 3-token message: "TOKEN0 TOKEN1 TOKEN2"
                string token0 = text[..firstSpace];
                string token1 = text[(firstSpace + 1)..secondSpace];

                // #227 — "CQ <modifier> <call>" (no grid) is a valid FT8 form.  Token 1 is a CQ
                // modifier (e.g. DX, POTA, 123), exempt from the callsign-shape check in this case
                // only.  The accept happens here, BEFORE the last-field rule below, which would
                // reject a callsign in the last position.
                if (token0.Equals("CQ", StringComparison.Ordinal) &&
                    IsCqModifier(token1) &&
                    IsParsedCallsign(text[(secondSpace + 1)..], grammarStore))
                    return true;

                if (IsCallsignShapeInvalid(token0, grammarStore) || IsCallsignShapeInvalid(token1, grammarStore))
                    return false;
            }
            else if (firstSpace > 0 && secondSpace > firstSpace && thirdSpace > secondSpace
                     && text.IndexOf(' ', thirdSpace + 1) < 0)
            {
                // Exactly 4-token message: "TOKEN0 TOKEN1 TOKEN2 TOKEN3"
                // Valid 4-token FT8 forms are "CQ <modifier> <callsign> <grid>"
                // (e.g. "CQ DX Q1ABC FN42", "CQ NA Q9XYZ EN37") and, since #228,
                // "CALL CALL R GRID" (e.g. "Q1ABC Q2XYZ R FN42").  ft8_lib renders the latter
                // form (message.c:952-953); the earlier rule that rejected it rested on D-009
                // false-alarm evidence (Category A) that predates the OSD sign fix (#215).
                // Every other non-CQ 4-token message stays rejected.
                string token0 = text[..firstSpace];
                if (!token0.Equals("CQ", StringComparison.Ordinal))
                {
                    string token1 = text[(firstSpace + 1)..secondSpace];
                    string token2 = text[(secondSpace + 1)..thirdSpace];
                    string token3 = text[(thirdSpace + 1)..];
                    if (!(token2.Equals("R", StringComparison.Ordinal) &&
                          IsAcknowledgedGrid(token3) &&
                          IsHashOrParsedCallsign(token0, grammarStore) &&
                          IsHashOrParsedCallsign(token1, grammarStore)))
                        return false;
                }
            }
            // 5+ token messages: not validated here.
        }

        // Quick count: only Standard QSO has exactly 3 space-separated tokens.
        int spaces = 0;
        foreach (char c in text) if (c == ' ') spaces++;

        // R5 Rule B — 5+ tokens: no valid FT8 message type has 5 or more tokens.
        // Valid forms top out at 4 tokens (CQ <modifier> <callsign> <grid>), already gated
        // above.  An OSD hit with ≥ 4 spaces is a CRC-14 false positive.
        if (spaces >= 4) return false;

        if (spaces != 2) return true; // Not 3-token — accept unconditionally.

        int    lastSpace = text.LastIndexOf(' ');
        string last      = text[(lastSpace + 1)..];

        // Terminal tokens (Standard QSO closing phase).
        if (last is "RRR" or "73" or "RR73") return true;

        // Type 4 hash notation — callsign not in per-call table.
        if (last.Contains('<')) return true;

        // dB report: [+-][0-9][0-9]
        // Received report: R[+-][0-9][0-9]
        if (IsDbReport(last)) return true;

        // 4-char candidate grid: [letter][letter][digit][digit]
        // Maidenhead letter indices must be in [0, 17] → letters in [A-R].
        // Values outside this range indicate impossible bit encodings.
        if (last.Length == 4 &&
            char.IsAsciiDigit(last[2]) &&
            char.IsAsciiDigit(last[3]))
        {
            if (char.IsAsciiLetter(last[0]) && char.IsAsciiLetter(last[1]))
                // Reject if either leading letter is beyond 'R' (Maidenhead index > 17).
                return char.ToUpperInvariant(last[0]) <= 'R' &&
                       char.ToUpperInvariant(last[1]) <= 'R';

            // Non-letter prefix (unusual contest serial or numeric form) — accept.
            return true;
        }

        // All-digit tokens: contest serial numbers (00000–97799) and other numeric fields.
        bool allDigits = last.Length > 0;
        foreach (char c in last) if (!char.IsAsciiDigit(c)) { allDigits = false; break; }
        if (allDigits) return true;

        // 3-token message with an unrecognisable last field — likely a false positive.
        return false;
    }

    /// <summary>Maximum letters in a CQ modifier (<c>CQ DX</c>, <c>CQ POTA</c>).</summary>
    private const int CqModifierLetterMax = 4;

    /// <summary>Digits in a numeric CQ modifier (<c>CQ 123</c>).</summary>
    private const int CqModifierDigitCount = 3;

    /// <summary>
    /// <c>true</c> when <paramref name="token"/> is a CQ modifier: 1 to
    /// <see cref="CqModifierLetterMax"/> letters A–Z, or exactly
    /// <see cref="CqModifierDigitCount"/> digits (#227).
    /// </summary>
    internal static bool IsCqModifier(string token)
    {
        if (token.Length == CqModifierDigitCount)
        {
            bool allDigits = true;
            foreach (char c in token) if (!char.IsAsciiDigit(c)) { allDigits = false; break; }
            if (allDigits) return true;
        }

        if (token.Length is < 1 or > CqModifierLetterMax) return false;
        foreach (char c in token)
            if (c < 'A' || c > 'Z') return false;
        return true;
    }

    /// <summary>Outcome of <see cref="JudgeContestForm"/>.</summary>
    private enum ContestFormVerdict
    {
        /// <summary>Not one of the two contest forms: the ordinary rules decide.</summary>
        NotThisForm,
        /// <summary>One of the two forms, every field well-formed.</summary>
        Accept,
        /// <summary>One of the two forms by shape, but a field is malformed.</summary>
        Reject,
    }

    /// <summary>Type 0.1's token that follows the first call: <c>RR73;</c> (the ';' is part of the token).</summary>
    private const string DxpeditionRr73Token = "RR73;";

    /// <summary>Type 3's optional leading token.</summary>
    private const string RttyTuToken = "TU;";

    /// <summary>Type 0.1 carries 5 tokens: call, <c>RR73;</c>, call, hashed call, report.</summary>
    private const int DxpeditionTokenCount = 5;

    /// <summary>Type 3's fewest tokens (call call RST serial) and most (TU; call call R RST serial).</summary>
    private const int RttyMinTokens = 4, RttyMaxTokens = 6;

    /// <summary>Type 0.1's report is an even number in this range (r5: -30 to +32 dB, steps of 2).</summary>
    private const int DxpeditionReportMin = -30, DxpeditionReportMax = 32;

    /// <summary>
    /// #225 (FR-149): recognises a type 0.1 or type 3 text by shape and shape-checks its fields.
    /// Call fields go through <see cref="IsHashOrParsedCallsign"/> (a <c>&lt;...&gt;</c> field is exempt);
    /// type 0.1's third call is always a hash field. Not a raised token limit: any other 5+ token text is
    /// not recognised here and is still rejected by Rule B.
    /// </summary>
    private static ContestFormVerdict JudgeContestForm(string text, ICallsignGrammarStore? grammarStore)
    {
        string[] t = text.Split(' ');
        foreach (string token in t)
            if (token.Length == 0) return ContestFormVerdict.NotThisForm;

        // Type 0.1: "K1ABC RR73; W9XYZ <KH1/KH7Z> -12"
        if (t.Length == DxpeditionTokenCount && t[1].Equals(DxpeditionRr73Token, StringComparison.Ordinal))
        {
            bool ok = IsHashOrParsedCallsign(t[0], grammarStore)
                   && IsHashOrParsedCallsign(t[2], grammarStore)
                   && IsHashField(t[3], grammarStore)
                   && IsDxpeditionReport(t[4]);
            return ok ? ContestFormVerdict.Accept : ContestFormVerdict.Reject;
        }

        // Type 3: "[TU; ]K1ABC W9XYZ [R ]579 0123" (or a state/province in place of the serial: "... 579 MA")
        if (t.Length is >= RttyMinTokens and <= RttyMaxTokens && IsRttyReport(t[^2]) && (IsRttySerial(t[^1]) || RttyMultipliers.Contains(t[^1])))
        {
            int  first   = t[0].Equals(RttyTuToken, StringComparison.Ordinal) ? 1 : 0;
            int  between = t.Length - first - 4;          // 0, or 1 for the "R" before the report
            bool shapeOk = between is 0 or 1 && (between == 0 || t[first + 2].Equals("R", StringComparison.Ordinal));
            bool ok = shapeOk
                   && IsHashOrParsedCallsign(t[first], grammarStore)
                   && IsHashOrParsedCallsign(t[first + 1], grammarStore);
            return ok ? ContestFormVerdict.Accept : ContestFormVerdict.Reject;
        }

        return ContestFormVerdict.NotThisForm;
    }

    /// <summary>
    /// #225 (FR-150): <c>true</c> when <paramref name="text"/> is a well-formed type 0.1 (DXpedition) or type 3 (ARRL RTTY Roundup)
    /// text. Such a message is display only: no consumer answers, engages or logs it.
    /// </summary>
    internal static bool IsContestFormMessage(string text, ICallsignGrammarStore? grammarStore = null) =>
        JudgeContestForm(text, grammarStore) == ContestFormVerdict.Accept;

    /// <summary>A hash field: <c>&lt;...&gt;</c> (unresolved) or <c>&lt;CALL&gt;</c> with a shape-valid call inside.</summary>
    private static bool IsHashField(string token, ICallsignGrammarStore? grammarStore)
    {
        if (token.Length < 3 || token[0] != '<' || token[^1] != '>') return false;
        string inner = token[1..^1];
        return inner == "..." || !IsCallsignShapeInvalid(inner, grammarStore);
    }

    /// <summary>Type 0.1's report: sign and two digits, an even number in -30..+32.</summary>
    private static bool IsDxpeditionReport(string token)
    {
        if (!IsDbReport(token) || token.Length != 3) return false;
        int value = int.Parse(token.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
        if (token[0] == '-') value = -value;
        return value is >= DxpeditionReportMin and <= DxpeditionReportMax && value % 2 == 0;
    }

    /// <summary>Type 3's RST: 529 to 599 (r3 = 2..9 as the middle digit).</summary>
    private static bool IsRttyReport(string token) =>
        token.Length == 3 && token[0] == '5' && token[1] is >= '2' and <= '9' && token[2] == '9';

    /// <summary>
    /// #343 (FR-147): type 3's state/province multipliers (s13 8001-8065), the same set as <c>rtty_multipliers</c> in
    /// <c>native/ft8_lib_vendor/ft8/message.c</c>, which records the source (public domain).
    /// </summary>
    private static readonly HashSet<string> RttyMultipliers = new(StringComparer.Ordinal)
    {
        "AL", "AK", "AZ", "AR", "CA", "CO", "CT", "DE", "FL", "GA",
        "HI", "ID", "IL", "IN", "IA", "KS", "KY", "LA", "ME", "MD",
        "MA", "MI", "MN", "MS", "MO", "MT", "NE", "NV", "NH", "NJ",
        "NM", "NY", "NC", "ND", "OH", "OK", "OR", "PA", "RI", "SC",
        "SD", "TN", "TX", "UT", "VT", "VA", "WA", "WV", "WI", "WY",
        "NB", "NS", "QC", "ON", "MB", "SK", "AB", "BC", "NWT", "NF",
        "LB", "NU", "YT", "PEI", "DC",
    };

    /// <summary>Type 3's serial: four digits (s13 0-7999).</summary>
    private static bool IsRttySerial(string token)
    {
        if (token.Length != 4) return false;
        foreach (char c in token) if (!char.IsAsciiDigit(c)) return false;
        return true;
    }

    /// <summary>
    /// <c>true</c> when <paramref name="token"/> matches <c>[A-R]{2}[0-9]{2}</c> — a
    /// Maidenhead 4-character grid (#228).
    /// </summary>
    internal static bool IsAcknowledgedGrid(string token) =>
        token.Length == 4 &&
        token[0] >= 'A' && token[0] <= 'R' &&
        token[1] >= 'A' && token[1] <= 'R' &&
        char.IsAsciiDigit(token[2]) &&
        char.IsAsciiDigit(token[3]);

    private static bool IsDbReport(string token)
    {
        ReadOnlySpan<char> t = token.AsSpan();
        if (t.Length == 4 && t[0] == 'R') t = t[1..];
        return t.Length == 3
               && (t[0] == '+' || t[0] == '-')
               && char.IsAsciiDigit(t[1])
               && char.IsAsciiDigit(t[2]);
    }

    /// <summary>
    /// Returns <c>true</c> when every character in <paramref name="s"/> is an uppercase
    /// hexadecimal digit (0–9, A–F).  Used by the D9-R2 hex-dump guard.
    /// </summary>
    private static bool IsAllUpperHex(string s)
    {
        foreach (char c in s)
            if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
                return false;
        return true;
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="token"/> is a callsign-position token
    /// that fails the ITU Radio Regulations Article 19 §19.68–19.69-derived shape
    /// grammar (D9-R3 guard, <c>f-002-callsign-structure-region-lookup</c>) — replacing
    /// the earlier length-only oversized-callsign check.
    /// </summary>
    /// <remarks>
    /// Exempt cases (always returns <c>false</c>):
    /// <list type="bullet">
    ///   <item>Hash-reference tokens beginning with <c>&lt;</c> (e.g. <c>&lt;...&gt;</c>).</item>
    ///   <item>Short pseudo-callsigns with ≤ 3 characters (CQ, DE, QRZ).</item>
    /// </list>
    /// <para>
    /// The shape grammar (design.md Decision 1) accepts a <em>superset</em> of the
    /// standard prefix–numeral–suffix form so that genuine Type 4 nonstandard/special-
    /// event callsign literals (D-011, <c>f-001-hashed-callsign-resolution</c>) are not
    /// rejected again via a different mechanism: a base callsign (before any portable
    /// suffix) is shape-valid when its <em>trailing</em> contiguous digit-run (the run
    /// immediately preceding the letters-only suffix) is 1 to
    /// <see cref="CallsignGrammarConfig.DigitRunMax"/> digits long, the suffix after
    /// that run is 1 to <see cref="CallsignGrammarConfig.SuffixLengthMax"/> letters, and
    /// the remaining leading prefix (1–4 alphanumeric characters containing at least one
    /// letter) accounts for everything before the digit-run. A token whose total or base
    /// length exceeds <see cref="CallsignGrammarConfig.TotalLengthMax"/> (default 11,
    /// unchanged from D-011 — the Type 4 <c>ihashcall</c>/<c>pack58</c> charset width) is
    /// rejected outright, before the shape check runs.
    /// </para>
    /// <para>
    /// This is what rejects <c>3AG9672ATCH</c>-class noise (digit-run <c>9672</c> — 4
    /// consecutive digits, exceeding the default cap of 3) while continuing to admit
    /// genuine nonstandard literals like <c>Q0D011ABCDE</c> (trailing digit-run
    /// <c>011</c> — 3 digits, within cap; prefix <c>Q0D</c>; suffix <c>ABCDE</c>).
    /// </para>
    /// <para>
    /// #226: a token with exactly one <c>/</c> is also shape-valid as <c>PREFIX/CALL</c> — the
    /// right half parses as a callsign shape and the left half is a prefix shape (1–4
    /// alphanumerics, at least one letter). The reserved-prefix exclusion applies to the base
    /// and, in that case, to the left half. Anything the left-base rule accepts stays accepted.
    /// </para>
    /// <para>
    /// A parsed prefix matching a reserved/never-allocated entry in
    /// <see cref="CallsignGrammarConfig.ReservedPrefixExclusions"/> with no synthetic
    /// carve-out is also rejected (Decision 2) — this is an exclusion signal, not a
    /// positive allow-list: a prefix absent from the table is never rejected on that
    /// basis alone.
    /// </para>
    /// </remarks>
    /// <param name="token">The callsign-position token to check.</param>
    /// <param name="grammarStore">
    /// Optional callsign shape-grammar store; falls back to
    /// <see cref="CallsignGrammarConfig.BuiltInDefault"/> when <c>null</c>.
    /// </param>
    internal static bool IsCallsignShapeInvalid(string token, ICallsignGrammarStore? grammarStore = null)
    {
        // Today's rule first: anything it accepts stays accepted (acceptance-only, #226).
        if (!IsCallsignShapeInvalidLeftBase(token, grammarStore)) return false;

        // #226 — a token with exactly one '/' may also be PREFIX/CALL: the RIGHT half is the
        // base callsign and the left half a prefix shape.  Two or more '/' keep today's result.
        int slashPos = token.IndexOf('/');
        if (slashPos < 0 || token.IndexOf('/', slashPos + 1) >= 0) return true;

        var config = grammarStore?.Current ?? CallsignGrammarConfig.BuiltInDefault;
        string left  = token[..slashPos];
        string right = token[(slashPos + 1)..];

        if (token.Length > config.TotalLengthMax || right.Length > config.TotalLengthMax) return true;
        if (!IsPrefixShape(left)) return true;
        if (!TryParseCallsignShape(right, config, out string rightPrefix)) return true;

        // The reserved-prefix exclusion applies to the base (right half) and, under this
        // branch, also to the left half — both as written and with trailing digits dropped
        // (the prefix a callsign built on it would carry).
        if (IsExcluded(config, rightPrefix) ||
            IsExcluded(config, left) ||
            IsExcluded(config, left.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')))
            return true;

        return false;
    }

    /// <summary>
    /// <c>true</c> when <paramref name="token"/> is a hash reference (<c>&lt;…&gt;</c>) or a
    /// token that genuinely PARSES as a callsign (see <see cref="IsParsedCallsign"/>).
    /// </summary>
    private static bool IsHashOrParsedCallsign(string token, ICallsignGrammarStore? grammarStore) =>
        token.StartsWith('<') || IsParsedCallsign(token, grammarStore);

    /// <summary>
    /// <c>true</c> when <paramref name="token"/> is shape-valid AND its base callsign
    /// (<see cref="BaseCallsign"/>) actually parses with <see cref="TryParseCallsignShape"/> —
    /// stricter than "not invalid", which also exempts hash references, tokens of 3 characters or
    /// fewer, and <c>RR73</c> (#227/#228, spec amendment 2).
    /// </summary>
    internal static bool IsParsedCallsign(string token, ICallsignGrammarStore? grammarStore = null)
    {
        if (token.StartsWith('<') || IsCallsignShapeInvalid(token, grammarStore)) return false;

        var config = grammarStore?.Current ?? CallsignGrammarConfig.BuiltInDefault;
        return TryParseCallsignShape(BaseCallsign(token, grammarStore), config, out _);
    }

    /// <summary>
    /// The one base-callsign rule (FR-142). No '/': the token. One '/': the left half if it parses as
    /// a callsign, otherwise the right half if it parses (a prefix before the call, #226), otherwise
    /// the left half. Two or more: the left half.
    /// </summary>
    internal static string BaseCallsign(string token, ICallsignGrammarStore? grammarStore = null)
    {
        int slashPos = token.IndexOf('/');
        if (slashPos < 0) return token;

        var left = token[..slashPos];
        if (token.IndexOf('/', slashPos + 1) >= 0) return left;

        var config = grammarStore?.Current ?? CallsignGrammarConfig.BuiltInDefault;
        if (TryParseCallsignShape(left, config, out _)) return left;

        var right = token[(slashPos + 1)..];
        return TryParseCallsignShape(right, config, out _) ? right : left;
    }

    private static bool IsExcluded(CallsignGrammarConfig config, string prefix)
    {
        if (prefix.Length == 0) return false;
        var exclusion = FindExclusion(config, prefix);
        return exclusion is not null && !exclusion.SyntheticCarveOut;
    }

    /// <summary>
    /// <c>true</c> when <paramref name="s"/> is a prefix shape: 1 to 4 alphanumeric
    /// characters containing at least one letter (the grammar
    /// <see cref="TryParseCallsignShape"/> applies to a callsign's leading prefix).
    /// </summary>
    private static bool IsPrefixShape(string s)
    {
        const int PrefixLengthMax = 4;
        if (s.Length == 0 || s.Length > PrefixLengthMax) return false;
        bool hasLetter = false;
        foreach (char c in s)
        {
            if (char.IsAsciiLetter(c)) hasLetter = true;
            else if (!char.IsAsciiDigit(c)) return false;
        }
        return hasLetter;
    }

    /// <summary>
    /// The pre-#226 shape check: the base callsign is the part before any '/'.
    /// </summary>
    private static bool IsCallsignShapeInvalidLeftBase(string token, ICallsignGrammarStore? grammarStore)
    {
        if (token.StartsWith('<')) return false;   // hash reference — always shape-valid
        if (token.Length <= 3)    return false;    // CQ / DE / QRZ / very short call — exempt

        // Terminal shorthand tokens are not callsign-position tokens even though the
        // 2-token "check both tokens" path (Gap A) calls this on every token
        // indiscriminately — a Type 4 shorthand message like "<...> RR73" has RR73 in
        // the token-1 position, which must not be evaluated against the shape grammar.
        // "RRR" and "73" are already exempt via the ≤3-char check above; "RR73" is the
        // only 4+ char terminal keyword.
        if (token.Equals("RR73", StringComparison.Ordinal)) return false;

        var config = grammarStore?.Current ?? CallsignGrammarConfig.BuiltInDefault;

        // Split on '/' to isolate the base callsign from any portable suffix
        // (/P, /M, /MM, /QRP, /A, or a compound second callsign) — evaluated
        // separately from the shape grammar, as today.
        int    slashPos = token.IndexOf('/');
        string baseCall = slashPos >= 0 ? token[..slashPos] : token;

        // Total-length ceiling: base callsign from standard Type 1 packing, OR a
        // literal Type 4 nonstandard callsign's full text (D-011) — checked before
        // the shape grammar so a merely-too-long token is rejected outright.
        if (baseCall.Length > config.TotalLengthMax || token.Length > config.TotalLengthMax)
            return true;

        if (!TryParseCallsignShape(baseCall, config, out string prefix))
            return true;

        // Decision 2: reserved/never-allocated prefix exclusion list, with an explicit
        // synthetic-use carve-out (NFR-021) — an additional signal, not a positive
        // allow-list. A prefix absent from the table is never rejected on this basis.
        var exclusion = FindExclusion(config, prefix);
        if (exclusion is not null && !exclusion.SyntheticCarveOut)
            return true;

        return false;
    }

    private static CallsignPrefixExclusion? FindExclusion(CallsignGrammarConfig config, string prefix)
    {
        foreach (var exclusion in config.ReservedPrefixExclusions)
            if (string.Equals(exclusion.Prefix, prefix, StringComparison.OrdinalIgnoreCase))
                return exclusion;
        return null;
    }

    /// <summary>
    /// Attempts to parse <paramref name="baseCall"/> into the three shape-grammar
    /// components (design.md Decision 1): a leading prefix (1–4 alphanumeric characters
    /// containing at least one letter), a trailing contiguous digit-run of 1 to
    /// <see cref="CallsignGrammarConfig.DigitRunMax"/> digits, and a letters-only suffix
    /// of 1 to <see cref="CallsignGrammarConfig.SuffixLengthMax"/> characters.
    /// </summary>
    /// <remarks>
    /// The digit-run is identified as the maximal contiguous run of digits ending at the
    /// <em>last</em> digit anywhere in <paramref name="baseCall"/> — not an arbitrary
    /// split — so digits earlier in the string (which belong to the prefix) cannot be
    /// used to dodge the digit-run cap. This is what distinguishes a genuine literal like
    /// <c>Q0D011ABCDE</c> (trailing run <c>011</c>, 3 digits) from garbage like
    /// <c>3AG9672ATCH</c> (trailing run <c>9672</c>, 4 digits — over cap).
    /// </remarks>
    private static bool TryParseCallsignShape(string baseCall, CallsignGrammarConfig config, out string prefix)
    {
        const int PrefixLengthMax = 4;
        prefix = "";

        int lastDigitIndex = -1;
        for (int i = baseCall.Length - 1; i >= 0; i--)
        {
            if (char.IsAsciiDigit(baseCall[i])) { lastDigitIndex = i; break; }
        }
        if (lastDigitIndex < 0) return false; // no mandatory call-area digit at all

        // Suffix: everything after the last digit — must be letters only.
        string suffix = baseCall[(lastDigitIndex + 1)..];
        if (suffix.Length == 0 || suffix.Length > config.SuffixLengthMax) return false;
        foreach (char c in suffix)
            if (!char.IsAsciiLetter(c)) return false;

        // Digit-run: the maximal contiguous run of digits ending at lastDigitIndex.
        int digitRunStart = lastDigitIndex;
        while (digitRunStart > 0 && char.IsAsciiDigit(baseCall[digitRunStart - 1]))
            digitRunStart--;
        int digitRunLength = lastDigitIndex - digitRunStart + 1;
        if (digitRunLength > config.DigitRunMax) return false;

        // Prefix: everything before the digit-run — 1–4 alphanumeric chars, ≥1 letter.
        string candidatePrefix = baseCall[..digitRunStart];
        if (candidatePrefix.Length == 0 || candidatePrefix.Length > PrefixLengthMax) return false;

        bool prefixHasLetter = false;
        foreach (char c in candidatePrefix)
        {
            if (char.IsAsciiLetter(c)) prefixHasLetter = true;
            else if (!char.IsAsciiDigit(c)) return false;
        }
        if (!prefixHasLetter) return false;

        prefix = candidatePrefix;
        return true;
    }

    // ── Region lookup (advisory bycatch, region-lookup capability) ────────────

    /// <summary>
    /// Extracts the callsign-position token in the "caller-identification" position from
    /// a plausible decode text — the station whose callsign identifies the transmission
    /// that produced this message — for the advisory region lookup (design.md Decision 4).
    /// Best-effort only: a <c>null</c> result simply leaves <see cref="DecodeResult.Region"/>
    /// unresolved ("Unknown"); it never affects decode acceptance.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    ///   <item>
    ///     <c>CQ [modifier] &lt;call&gt; [grid]</c>: the CQ caller's own callsign — token 1
    ///     for the 2/3-token forms, token 2 for the 4-token <c>CQ &lt;modifier&gt; &lt;call&gt; &lt;grid&gt;</c> form
    ///     (mirrors <c>web/js/main.js</c>'s <c>extractCqCallsign</c>).
    ///   </item>
    ///   <item>
    ///     Standard QSO <c>&lt;to&gt; &lt;from&gt; &lt;ext&gt;</c> form: token 1 (the "from"/sender
    ///     field — the station identifying itself in this transmission), falling back to
    ///     token 0 when token 1 is a hash reference or a terminal keyword.
    ///   </item>
    /// </list>
    /// </remarks>
    internal static string? ExtractPrimaryCallsignToken(string text, ICallsignGrammarStore? grammarStore = null)
    {
        var tokens = text.Split(' ');
        if (tokens.Length == 0) return null;

        // #225 (FR-150): the two contest forms. Token 1 of a type 0.1 text is "RR73;", which is not a callsign; the station
        // that sent it is its hashed call (the last-but-one token), usable only when the hash resolved. In a type 3 text the
        // sender is the second call, after an optional leading "TU;".
        switch (JudgeContestForm(text, grammarStore))
        {
            case ContestFormVerdict.Accept when tokens.Length == DxpeditionTokenCount && tokens[1].Equals(DxpeditionRr73Token, StringComparison.Ordinal):
                return tokens[3].Length > 2 && tokens[3] != "<...>" ? BaseCallsign(tokens[3][1..^1], grammarStore) : null;
            case ContestFormVerdict.Accept:
                int firstCall = tokens[0].Equals(RttyTuToken, StringComparison.Ordinal) ? 1 : 0;
                return IsCandidateCallsignToken(tokens[firstCall + 1]) ? BaseCallsign(tokens[firstCall + 1], grammarStore) : null;
            case ContestFormVerdict.Reject:
                return null;
        }

        if (tokens[0].Equals("CQ", StringComparison.Ordinal))
        {
            if (tokens.Length < 2) return null;

            // FR-142: the rule TryParseCq uses. A modifier (DX, POTA, 123) is skipped only when what
            // follows it parses as a callsign.
            string candidate = tokens.Length >= 3 && IsCqModifier(tokens[1]) && IsParsedCallsign(tokens[2], grammarStore)
                ? tokens[2]
                : tokens[1];
            return IsCandidateCallsignToken(candidate) ? BaseCallsign(candidate, grammarStore) : null;
        }

        if (tokens.Length >= 2 && IsCandidateCallsignToken(tokens[1]))
            return BaseCallsign(tokens[1], grammarStore);

        if (tokens.Length >= 1 && IsCandidateCallsignToken(tokens[0]))
            return BaseCallsign(tokens[0], grammarStore);

        return null;
    }

    private static bool IsCandidateCallsignToken(string token)
        => token.Length > 0 && token[0] != '<' && token is not ("RRR" or "73" or "RR73");
}
