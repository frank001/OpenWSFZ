using System.Text.Json.Serialization;

namespace OpenWSFZ.Abstractions;

/// <summary>
/// Runtime-configurable OSD gate parameters for the FT8 decode pipeline
/// (decoder-settings-page, shim 20260030).
///
/// <para>
/// <see cref="KMinScorePass2"/> and <see cref="OsdCorrThreshold"/> default to the D-009
/// R&amp;R study calibrated values; <see cref="OsdNhardMax"/> defaults to 24
/// (OSD-FIX R4, 2026-10-09, see its own doc comment).
/// A null <see cref="AppConfig.Decoder"/> is treated by all consumers as equivalent
/// to <c>new DecoderConfig()</c>, preserving the calibrated operating point for
/// existing config files that predate this feature.
/// </para>
/// </summary>
public sealed record DecoderConfig
{
    // ── Deserialization note (Lesson 6 / D-WFC-001 pattern) ─────────────────────
    //
    // STJ source-generation initialises value-type fields from JSON using CLR defaults
    // (int → 0, float → 0.0f) for fields absent from the JSON object.  Since these
    // fields have non-zero defaults (10, 0.10f, 60), a [JsonConstructor] with matching
    // parameter defaults is required so that a partial or empty JSON decoder object
    // deserialises to the calibrated values rather than zero-values.
    // ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Deserialization constructor used by the STJ source-generated context.
    /// Parameter defaults ensure fields absent from older config files load with
    /// calibrated values rather than CLR zero-defaults (Lesson 6 / D-WFC-001 pattern).
    /// </summary>
    [JsonConstructor]
    public DecoderConfig(
        int   kMinScorePass2           = 10,
        float osdCorrThreshold         = 0.10f,
        int   osdNhardMax              = 24,
        bool  nhard40MigrationApplied  = false,
        bool  nhard24MigrationApplied  = false,
        // COH-FB-AUDIO: in the constructor with its default (Both), for the same reason as the fields above.
        CoherentFallbackAudio coherentFallbackAudio = CoherentFallbackAudio.Both,
        // COH-GATE-G R-F4: in the constructor with its default (true since v0.69), for the same reason as the fields above.
        bool coherentFallbackResidualUngated = true,
        // T1-ROUND0 (FR-152): in the constructor with its default (true, the Captain's decision of 2026-12-06), for the same reason.
        bool coherentFallbackPrimaryUngated = true,
        // START-CUT (FR-168): in the constructor with its default (true, the Captain's decision of 2026-12-12), for the same reason.
        bool startCutRetry = true,
        // OSD-RESCUE (FR-174): in the constructor with its default (true, the Captain's decision of 2026-12-13), for the same reason as the fields above.
        bool osdRescue = true,
        // OSD-WEAK (FR-177): in the constructor with its default (true, the Captain's "Default ON" of 2026-12-13), for the same reason as the fields above.
        bool osdWeak = true,
        // OSD-ACT (FR-181): in the constructor with its default (false, the Captain's lean to hiding them), for the same reason as the fields above.
        bool osdShowUnconfirmed = false,
        // OSD-RESCUE3 (FR-185): in the constructor with its default (true, the Captain's "Default ON" of 2026-12-14), for the same reason as the fields above.
        bool osdRescueOrder3 = true,
        // CQ-AP: in the constructor with its default (false), for the same reason as the fields above.
        bool cqApEnabled = false,
        // COH-RES-CAND v2: in the constructor with its default (false), for the same reason as the fields above.
        bool coherentFallbackResidualCandidates = false,
        // XC-BUILD: in the constructor with their defaults (false), for the same reason as the fields above.
        bool crossCyclePrior = false,
        bool crossCyclePriorShadow = false,
        // DR-2 step 2a: in the constructor with their defaults (automatic threads), for the same reason as the fields above.
        int threads = DefaultThreads,
        // DR-2 step 2d: in the constructor with its default ("normal"), for the same reason as the fields above.
        string? effort = DecoderEffortNames.Normal,
        // FR-131: in the constructor with their defaults (on, 13.0 s), for the same reason as the fields above.
        bool partialPassEnabled = true,
        double partialPassAtSeconds = DefaultPartialPassAtSeconds)
    {
        PartialPassEnabled = partialPassEnabled;
        PartialPassAtSeconds = partialPassAtSeconds;
        KMinScorePass2          = kMinScorePass2;
        OsdCorrThreshold        = osdCorrThreshold;
        OsdNhardMax             = osdNhardMax;
        Nhard40MigrationApplied = nhard40MigrationApplied;
        Nhard24MigrationApplied = nhard24MigrationApplied;
        CoherentFallbackAudio   = coherentFallbackAudio;
        CoherentFallbackResidualUngated = coherentFallbackResidualUngated;
        CoherentFallbackPrimaryUngated = coherentFallbackPrimaryUngated;
        StartCutRetry = startCutRetry;
        OsdRescue = osdRescue;
        OsdWeak = osdWeak;
        OsdRescueOrder3 = osdRescueOrder3;
        OsdShowUnconfirmed = osdShowUnconfirmed;
        CqApEnabled = cqApEnabled;
        CoherentFallbackResidualCandidates = coherentFallbackResidualCandidates;
        CrossCyclePrior = crossCyclePrior;
        CrossCyclePriorShadow = crossCyclePriorShadow;
        Threads = threads;
        Effort = effort ?? DecoderEffortNames.Normal;
    }

    /// <summary>The default of <see cref="PartialPassAtSeconds"/>: seconds of captured audio at which the partial pass runs.</summary>
    public const double DefaultPartialPassAtSeconds = 13.0;

    /// <summary>The smallest accepted <see cref="PartialPassAtSeconds"/> value.</summary>
    public const double MinPartialPassAtSeconds = 12.0;

    /// <summary>The largest accepted <see cref="PartialPassAtSeconds"/> value.</summary>
    public const double MaxPartialPassAtSeconds = 14.5;

    /// <summary><paramref name="seconds"/> clamped to [<see cref="MinPartialPassAtSeconds"/>, <see cref="MaxPartialPassAtSeconds"/>]; not a number reads as the default.</summary>
    public static double ClampPartialPassAtSeconds(double seconds)
        => double.IsNaN(seconds) ? DefaultPartialPassAtSeconds : Math.Clamp(seconds, MinPartialPassAtSeconds, MaxPartialPassAtSeconds);

    /// <summary>The value of <see cref="Threads"/> that means "automatic": as many workers as the PC has logical processors, up to <see cref="MaxThreads"/>.</summary>
    public const int AutoThreads = 0;

    /// <summary>The default of <see cref="Threads"/>: <see cref="AutoThreads"/> (the most the PC supports; the operator can lower it).</summary>
    public const int DefaultThreads = AutoThreads;

    /// <summary>The smallest accepted <see cref="Threads"/> value.</summary>
    public const int MinThreads = 1;

    /// <summary>The largest accepted <see cref="Threads"/> value.</summary>
    public const int MaxThreads = 16;

    /// <summary>
    /// Pass-1 candidate score floor.
    /// Controls how many pass-1 candidates are admitted to LDPC/OSD.
    /// Lower values increase sensitivity (more co-channel decode attempts) at the cost
    /// of more false positives.  Valid API range: [5, 30].
    /// Default: 10 (D-009 calibrated: S5 FP −94%, S7 co-channel sweep 86.67%).
    /// </summary>
    public int   KMinScorePass2   { get; init; } = 10;

    /// <summary>
    /// OSD normalised correlation gate.
    /// Candidates whose normalised inner-product score (corr/norm) is below this
    /// threshold are rejected as likely noise CRC-14 coincidences.
    /// Valid API range: [0.05, 0.40].
    /// Default: 0.10f (D-009 calibrated: R5 two-feature gate operating point).
    /// </summary>
    public float OsdCorrThreshold { get; init; } = 0.10f;

    /// <summary>
    /// OSD maximum Hamming-distance gate.
    /// Candidates with more hard-decision bit errors than this value are rejected.
    /// Genuine decodes cluster low; noise CRC-14 coincidences cluster near 87 (= 174/2).
    /// Valid API range: [24, 100] (24 is the lowest value the OSD-FIX TEST measured, so it
    /// is the lowest allowed).
    /// <para>
    /// Default: 24 (OSD-FIX R4, 2026-10-09). Validated on replay of one 40 m night (860 cycles),
    /// Test B's not-confirmed count is an upper bound on false decodes; not measured live, other
    /// bands or fading/drift untested — never cite this default as "safe". The CORRECTED OSD (shim
    /// 20260060) is what makes 24 meaningful: under the old sign-inverted OSD no accept below
    /// <c>nhard</c> 28 ever occurred, so 24 on an unfixed DLL would simply switch the OSD off.
    /// </para>
    /// <para>
    /// History: 40 was the <c>NHARD40-DEFAULT</c> arm's value (2026-09-12, 60→40), calibrated
    /// against the inverted OSD.
    /// </para>
    /// <para>
    /// The old "60 (D-009 calibrated: S5/S7 histogram operating point)" framing is
    /// retired: the <c>NHARD40-DEFAULT</c> <c>CC</c> leg's R6 finding established that the
    /// 2026-06-20 S7 "genuine" OSD population this calibration rested on was false accepts,
    /// not genuine decodes (native <c>decode.c:41</c> still carries the now-known-false
    /// claim — flagged to the Architect separately, not fixed by this change).
    /// </para>
    /// <para>
    /// <b>Deliberate C#/native divergence:</b> the native <c>ft8_shim.c</c> binary's own
    /// compiled-in <c>decode.c:41</c> default stays 60 — this managed default is what the
    /// daemon actually passes to <c>SetDecodeParams</c> at startup, so the shim's
    /// compiled-in default and the daemon's effective default are now different numbers
    /// on purpose. A future native-side change to match is a separate, native-rebuild-gated
    /// task, not this one.
    /// </para>
    /// </summary>
    public int   OsdNhardMax      { get; init; } = 24;

    /// <summary>
    /// One-time migration marker (M2, <c>NHARD40-DEFAULT</c>, 2026-09-12): set to
    /// <c>true</c> the first time <see cref="OsdNhardMax"/>'s persisted value of exactly
    /// <c>60</c> is migrated to the new code default of <c>40</c> by
    /// <c>JsonConfigStore.Load()</c>, so that an operator who deliberately restores
    /// <c>60</c> afterwards is not silently re-migrated back to <c>40</c> on a later
    /// restart.
    /// <para>
    /// <b>Server-owned — no request body may ever set or clear this field.</b>
    /// <c>POST /api/v1/config</c> full-replaces <see cref="OpenWSFZ.Abstractions.AppConfig"/>
    /// and <c>web/js/settings.js</c> only ever sends the other three decoder fields, never
    /// this marker; the handler carries it forward from the already-persisted config
    /// regardless of what (if anything) the request body's <c>decoder</c> object contains.
    /// Only <c>JsonConfigStore.Load()</c>'s own migration logic may flip it to <c>true</c>.
    /// </para>
    /// </summary>
    public bool  Nhard40MigrationApplied { get; init; } = false;

    /// <summary>
    /// One-time migration marker (OSD-FIX R4, 2026-10-09): means "no 40 -> 24 migration is pending for
    /// this install" (the #199 rule). <c>JsonConfigStore.Load()</c> sets it <c>true</c> when it migrates a
    /// persisted exactly-40 <see cref="OsdNhardMax"/> to 24, and also whenever it loads a decoder section
    /// that carries it <c>false</c> with any other value, so a later deliberate 40 is never re-migrated.
    /// <para>
    /// <b>Server-owned — no request body may set or clear it</b> (<c>POST /api/v1/config</c> keeps the stored value;
    /// a decoder section created from nothing gets <c>true</c>). An absent key deserialises to <c>false</c>.
    /// </para>
    /// </summary>
    public bool  Nhard24MigrationApplied { get; init; } = false;

    /// <summary>
    /// COH-FB-AUDIO: which audio the coherent fallback reads: <see cref="Abstractions.CoherentFallbackAudio.Original"/> (the cycle's input audio, the
    /// fallback as it was), <see cref="Abstractions.CoherentFallbackAudio.Residual"/> (the cycle's last residual buffer, with the decoded signals
    /// subtracted; steps down to the original audio when none is available) or <see cref="Abstractions.CoherentFallbackAudio.Both"/> (both runs, merged
    /// by payload, the residual row kept where both found a payload). <b>Default <c>Both</c></b>: an absent key reads <c>Both</c> (as does a
    /// missing <c>decoder</c> section); an explicit value stays. Config file and
    /// API only (no Settings-page control); the POST is an overlay, so a body without the key leaves it as it was. Serialised by name. Read once per
    /// window; takes effect on the next window. Decodes it produces are a new era ("FB-AUDIO"): never pool them with figures from another value.
    /// </summary>
    public CoherentFallbackAudio CoherentFallbackAudio { get; init; } = CoherentFallbackAudio.Both;

    /// <summary>
    /// COH-GATE-G R-F4: when <c>true</c> and <see cref="CoherentFallbackAudio"/> is <see cref="Abstractions.CoherentFallbackAudio.Both"/>, a fallback row
    /// of the run that read the residual audio whose payload is new and CRC-valid but whose F1b is above T1 (state GatedOut) is published as if it were
    /// at or below T1; the original-audio run keeps T1. <b>Default <c>true</c></b> (since v0.69, the Captain's decision of 2026-11-09): an absent key reads
    /// <c>true</c> (as does a missing <c>decoder</c> section); an explicit <c>false</c> stays off and leaves the fallback as it was before the setting existed.
    /// It has no effect in the <c>Original</c> and <c>Residual</c> modes (default is <c>Both</c>). Config file and API only (no Settings-page control); the POST is an overlay, so a
    /// body without the key leaves it as it was. Read once per window; takes effect on the next window. Its default turning on starts a new live era
    /// ("RF4+L1' ON"): never pool its decodes with figures from the setting off.
    /// </summary>
    public bool CoherentFallbackResidualUngated { get; init; } = true;

    /// <summary>
    /// T1-ROUND0 (FR-152): when <c>true</c>, round 0 of the lean decode also publishes a tier-B row whose payload is new and CRC-valid but whose F1b is above T1 (state GatedOut),
    /// marked ungated like a residual-round row. <b>Default <c>true</c></b> (the Captain's decision of 2026-12-06, after the whole-night OFF/ON replay): an absent key reads <c>true</c> (as does a missing <c>decoder</c> section), so an existing config file gets it ON on upgrade; an explicit <c>false</c> stays off and leaves round 0 as it was.
    /// It applies in every <see cref="CoherentFallbackAudio"/> mode (round 0 reads the original audio in each) and not with <c>effort = fast</c> (no tier B). Config file and API only
    /// (no Settings-page control); the POST is an overlay. Read once per cycle; takes effect on the next cycle.
    /// </summary>
    public bool CoherentFallbackPrimaryUngated { get; init; } = true;

    /// <summary>
    /// START-CUT (FR-168): when <c>true</c>, round 0 of the lean decode retries a candidate with sync score 14 or above on which the first decode attempt failed, with the
    /// likelihoods of its first 4 to 20 data symbols set to zero (a strong signal whose start is missing or damaged). <b>Default <c>true</c></b> (the Captain's decision of 2026-12-12,
    /// after the whole-night OFF/ON replay): an absent key reads <c>true</c> (as does a missing <c>decoder</c> section), so an existing config file gets it ON on upgrade; an explicit <c>false</c>
    /// stays off and leaves round 0 as it was. It applies in every <see cref="CoherentFallbackAudio"/>
    /// mode and <c>effort</c>. Config file and API only (no Settings-page control); the POST is an overlay. Read once per cycle; takes effect on the next cycle.
    /// </summary>
    public bool StartCutRetry { get; init; } = true;

    /// <summary>
    /// OSD-RESCUE (FR-174, #347): when <c>true</c>, last in round 0, a candidate with sync score 14 or above that nothing decoded is tried with an ordered-statistics
    /// decode. The word is published only if every callsign in it was heard in an earlier cycle within the last 60 minutes, and it is given to no automatic QSO
    /// service, spot uploader or external feed. <b>Default <c>true</c></b> (the Captain's decision of 2026-12-13, after two whole-night replays): an absent key reads <c>true</c> (as does a missing
    /// <c>decoder</c> section), so an existing config file gets it ON on upgrade; an explicit <c>false</c> stays off. Config file
    /// and API only (no Settings-page control); the POST is an overlay. Read once per cycle; takes effect on the next cycle.
    /// </summary>
    public bool OsdRescue { get; init; } = true;

    /// <summary>
    /// OSD-RESCUE3 (FR-185): when <c>true</c> and <see cref="OsdRescue"/> is on, the rescue's ordered-statistics decode searches every flip of up to three of the
    /// most reliable basis bits instead of up to two. Its words follow every <see cref="OsdRescue"/> rule. Does nothing with <see cref="OsdRescue"/> off.
    /// <b>Default <c>true</c></b> (the Captain's decision of 2026-12-14, after the whole-night OFF/ON replay): an absent key reads <c>true</c> (as does a missing
    /// <c>decoder</c> section), so an existing config file gets it ON on upgrade; an explicit <c>false</c> stays off. Config file and API only (no Settings-page
    /// control); the POST is an overlay. Read once per cycle; takes effect on the next cycle.
    /// </summary>
    public bool OsdRescueOrder3 { get; init; } = true;

    /// <summary>
    /// OSD-WEAK (FR-176, FR-177): when <c>true</c>, last in round 0, a candidate with sync score below 14 that nothing decoded, and on which the second decode tier found
    /// no valid word, gets one ordered-statistics decode of that tier's likelihoods. Its words follow every <see cref="OsdRescue"/> rule (the recently-heard gate,
    /// published last, no automatic QSO service, spot uploader or external feed). Independent of <see cref="OsdRescue"/>; does nothing under <c>effort: fast</c>.
    /// <b>Default <c>true</c></b> (the Captain's decision of 2026-12-13, after the whole-night OFF/ON replay): an absent key reads <c>true</c> (as does a missing
    /// <c>decoder</c> section), so an existing config file gets it ON on upgrade; an explicit <c>false</c> stays off. Config file and API only (no Settings-page
    /// control); the POST is an overlay. Read once per cycle; takes effect on the next cycle.
    /// </summary>
    public bool OsdWeak { get; init; } = true;

    /// <summary>
    /// OSD-ACT (FR-181): an ordered-statistics row is actionable only when the live test passes (FR-179). <c>false</c>, the default (an absent key reads <c>false</c>, as
    /// does a missing <c>decoder</c> section): a row that fails is not shown, logged or sent anywhere, only counted. <c>true</c>: it is shown in the panel with a mark,
    /// written to ALL.TXT, sent nowhere and not selectable. Config file and API only (no Settings-page control); the POST is an overlay. Read once per cycle.
    /// </summary>
    public bool OsdShowUnconfirmed { get; init; }

    /// <summary>
    /// CQ-AP: when <c>true</c>, a candidate whose normal decode attempt failed (the QSO-context AP attempt included) gets ONE more attempt, a CQ a-priori
    /// one: payload bits 0-28 (the first call field, the token <c>CQ</c>) and 74-76 (<c>i3</c> = 1) are forced, belief propagation only (OSD is never run
    /// on it), in every pass and on every buffer the native decode runs on. It only adds: a decode the normal attempt makes is never replaced. A decode it
    /// makes carries the tag <see cref="ApKind.Cq"/>, passes the same CRC, plausibility filter and text de-duplication as any other, and is <b>not
    /// uploaded to PSK Reporter</b>. <b>Default <c>false</c></b>: an absent key reads <c>false</c> (as does a missing <c>decoder</c> section) and the decoder
    /// is exactly as it was before the setting existed. Turning it on starts a new era: never pool its decodes with figures from the setting off. CQs from
    /// <c>/P</c> callers (<c>i3</c> = 2) are out of reach. Config file and API only (no Settings-page control); the POST is an overlay, so a body without the
    /// key leaves it as it was. Read once per window; takes effect on the next window.
    /// </summary>
    public bool CqApEnabled { get; init; } = false;

    /// <summary>
    /// COH-RES-CAND v2: when <c>true</c>, the coherent fallback in <c>Both</c> mode with a residual buffer makes a THIRD, last run: the residual audio with
    /// THAT buffer's own candidate snapshot, on whatever budget is left after today's two runs (which are unchanged). Its new-text rows (text not already
    /// published in the cycle) are kept only when their published integer frequency is at most 1097 Hz (the gate frozen from #272's data, Stage 0 record
    /// and Amendment 2 of the COH-RES-CAND v2 spec) and always pass F1b: R-F4's ungating never applies to them. <b>Default <c>false</c></b>: an absent key
    /// reads <c>false</c> and every code path is as it was (no extra snapshot is taken, no third run). It acts only in <c>Both</c> mode; in <c>Original</c> and <c>Residual</c> modes it has no effect. Config file and API
    /// only (no Settings-page control); the POST is an overlay, so a body without the key leaves it as it was. Read once per window; takes effect on the
    /// next window. Turning it on starts a new live era: never pool its decodes with figures from the setting off.
    /// </summary>
    public bool CoherentFallbackResidualCandidates { get; init; }

    /// <summary>
    /// XC-BUILD (cross-cycle template stage): when <c>true</c>, the decoder keeps the messages published in batches 1 to 5 of each staged cycle for 90 s and, on a staged cycle with a residual buffer, tests the
    /// messages published 30, 60 and 90 s earlier as known 79-tone templates on that buffer (a managed energy detector searched in a window around each prior's position), publishing detections as <b>batch 6</b>
    /// after every other batch. <b>Default <c>false</c></b>: an absent key reads <c>false</c> and every code path, every published row and every log line is as it was (nothing is stored, nothing is written).
    /// Needs the coherent fallback on and Deep depth to have a residual buffer; otherwise the stage is a counted, logged skip. The detection threshold is a shipped constant, not a setting. Config file and API
    /// only (no Settings-page control); the POST is an overlay, so a body without the key leaves it as it was. Read once per window; takes effect on the next window. Turning it on starts a new live era: never
    /// pool its decodes with figures from the setting off.
    /// </summary>
    public bool CrossCyclePrior { get; init; }

    /// <summary>
    /// XC-BUILD (shadow null): when <c>true</c> <b>and</b> <see cref="CrossCyclePrior"/> is on, the same detector, window and threshold also run on the OPPOSITE-parity priors (published 15, 45 and 75 s earlier)
    /// against the same buffer; those detections are counted and logged, never published and never stored, so an arm can measure the false rate instead of inheriting it. <b>Default <c>false</c></b> and it stays
    /// off at the station unless the Captain turns it on. No effect while <see cref="CrossCyclePrior"/> is off. Config file and API only; the POST is an overlay. Read once per window.
    /// </summary>
    public bool CrossCyclePriorShadow { get; init; }


    /// <summary>
    /// DR-2 step 2a: the lean engine's worker count (<c>decoder.threads</c>): candidates are processed in parallel on a fixed pool created once. Valid
    /// range 1 to 16 explicit; <b>0 or an absent key is automatic</b> (the default): <c>min(logical processors, 16)</c>, resolved where it is applied (see <see cref="ResolveThreads(int)"/>).
    /// A negative value is clamped to 1 and a value above 16 to 16 (it never turns into automatic).
    /// The lean engine's output does not depend on it. Config file and API only; read once per window.
    /// </summary>
    public int Threads { get; init; } = DefaultThreads;

    /// <summary>
    /// DR-2 step 2d (FR-108): how much the lean engine does per cycle, as the config-file string <c>"normal"</c> or <c>"fast"</c>. <b>Default <c>"normal"</c></b>: an absent
    /// key, a missing <c>decoder</c> section and any unrecognised value read as <c>normal</c> (see <see cref="GetEffortKind"/>). <c>"fast"</c> runs no tier B and one
    /// subtract-and-retry round. The string is kept as written; config file and API only; the POST is an overlay;
    /// read once per window, effective on the next window.
    /// </summary>
    public string Effort { get; init; } = DecoderEffortNames.Normal;

    /// <summary>
    /// decodes-before-slot-end (FR-131, <c>decoder.partialPassEnabled</c>): one extra first-round decode of the audio so far, before the slot ends; its
    /// rows are ordinary decodes (panel, ALL.TXT, UDP, PSK Reporter), and the full-window decode is unchanged. <b>Default <c>true</c></b>: an absent key
    /// reads <c>true</c> (as does a missing <c>decoder</c> section). The POST is an overlay; read once per window. A stored
    /// <c>earlyDecodeEnabled</c> (removed) switches nothing on.
    /// </summary>
    public bool PartialPassEnabled { get; init; } = true;

    /// <summary>
    /// FR-131 (<c>decoder.partialPassAtSeconds</c>): seconds of captured audio at which the partial pass runs. Default 13.0; range 12.0 to 14.5: a value
    /// outside it is clamped wherever it comes from (file, POST, code), see <see cref="ClampPartialPassAtSeconds"/>. Read once per window.
    /// </summary>
    public double PartialPassAtSeconds
    {
        get => _partialPassAtSeconds;
        init => _partialPassAtSeconds = ClampPartialPassAtSeconds(value);
    }

    private readonly double _partialPassAtSeconds = DefaultPartialPassAtSeconds;

    /// <summary><see cref="Effort"/> as the enum (a method, not a property: the config record's serialiser and its absent-key test enumerate properties): <c>fast</c> only for the word "fast".</summary>
    public DecoderEffort GetEffortKind() => DecoderEffortNames.Parse(Effort);

    /// <summary>
    /// <see cref="Threads"/> as stored, with an out-of-range value clamped: <see cref="AutoThreads"/> (0) stays 0 (automatic); a negative value becomes
    /// <see cref="MinThreads"/>; a value above <see cref="MaxThreads"/> becomes <see cref="MaxThreads"/>.
    /// </summary>
    [JsonIgnore]
    public int ClampedThreads => Threads == AutoThreads ? AutoThreads : Math.Clamp(Threads, MinThreads, MaxThreads);

    /// <summary>The worker count in force on a host with <paramref name="processorCount"/> logical processors (see <see cref="ResolveThreads(int,int)"/>).</summary>
    public int ResolveThreads(int processorCount) => ResolveThreads(Threads, processorCount);

    /// <summary>
    /// Pure resolver for the lean engine's worker count: 0 is automatic and gives <c>min(processorCount, <see cref="MaxThreads"/>)</c>, at least 1; any other value
    /// is explicit and is clamped to [<see cref="MinThreads"/>, <see cref="MaxThreads"/>] (a negative value is 1, never automatic).
    /// </summary>
    public static int ResolveThreads(int configured, int processorCount)
        => configured == AutoThreads
            ? Math.Clamp(processorCount, MinThreads, MaxThreads)
            : Math.Clamp(configured, MinThreads, MaxThreads);
}
