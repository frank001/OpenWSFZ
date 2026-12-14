using System.Runtime.InteropServices;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Ft8.Interop;

/// <summary>
/// What a lean cycle is asked to do: the worker count, whether the CQ a-priori attempt runs (<c>decoder.cqApEnabled</c>), the wall-clock
/// budget tier B and CQ-AP may still spend (<c>null</c> = none), and a candidate cap (0 = the primary pass's 140; tests lower it).
/// Step 2c: <paramref name="Rounds"/> runs the subtract-and-retry loop after round 0 (off by default, so a step-2b caller is unchanged),
/// <paramref name="MaxRounds"/> caps it (0 = 3), <paramref name="ResidualUngated"/> and <paramref name="ResidualCandidates"/> carry
/// <c>decoder.coherentFallbackResidualUngated</c> and <c>decoder.coherentFallbackResidualCandidates</c> (each only with the fallback audio mode Both),
/// and <paramref name="ExpireRound"/> is a TEST HOOK: the budget is treated as gone at that round's decode stage (0 = none).
/// Step 2d: <paramref name="NoTierB"/> is <c>decoder.effort = fast</c> (no tier B in any round; the caller also sets <paramref name="MaxRounds"/> to 1) and
/// <paramref name="WantResidual"/> asks for the final residual buffer (<see cref="LeanCycleOutcome.Residual"/>).
/// Step 2e: <paramref name="SkipFits"/> turns on the fit-skip rule (a result is fitted only if a failed candidate of its round lies in its patch window; off by default
/// here, on in the daemon's lean cycle) and <paramref name="InjectErrorRound"/> is a TEST HOOK (a simulated allocation failure after the first chunk of that round's fits).
/// SUB-PROBE: <paramref name="Probe"/> asks for the test-only probe rows (<see cref="LeanCycleOutcome.ProbeRows"/>); <paramref name="ProbeCapacity"/> is the buffer's row capacity
/// (default <see cref="LeanProbe.MaxRows"/>, the worst case; tests lower it to exercise the overflow). The daemon never sets either.
/// FINE-GRID: <paramref name="Thin"/> drops a candidate when an already kept, higher-scoring one lies within 6.25 Hz and 0.16 s (before the cap), and <paramref name="TimeOsr"/> /
/// <paramref name="FreqOsr"/> set the search grid's oversampling (0 = today's 2; only 2 or 4 are valid, anything else is a native error). Lean only, all off by default; the classic decoder never reads them.
/// T1-ROUND0 (FR-151): <paramref name="PrimaryUngated"/> carries <c>decoder.coherentFallbackPrimaryUngated</c>: round 0 also publishes a tier-B row whose F1b is above T1 (off by default; independent of the fallback audio mode).
/// START-CUT (FR-167): <paramref name="StartRetry"/> carries <c>decoder.startCutRetry</c>: round 0 retries a strong candidate that failed tier A with the start of its message blanked (off by default).
/// OSD-RESCUE (FR-170): <paramref name="OsdRescue"/> carries <c>decoder.osdRescue</c>: last in round 0, strong candidates nothing decoded get the ordered-statistics rescue; its rows are tier <see cref="LeanTier.Osd"/> (off by default).
/// OSD-RESCUE3 (FR-185): <paramref name="OsdRescueOrder3"/> carries <c>decoder.osdRescueOrder3</c>: the rescue's ordered statistics search order 3; nothing without <paramref name="OsdRescue"/> (off by default).
/// OSD-WEAK (FR-176): <paramref name="OsdWeak"/> carries <c>decoder.osdWeak</c>: after the rescue, weak candidates nothing decoded get one ordered-statistics decode of tier B's likelihoods; same tier <see cref="LeanTier.Osd"/> (off unless asked here; the setting itself defaults to on).
/// PATH-LOG: <paramref name="WantOrigin"/> asks for <see cref="LeanCycleOutcome.Origins"/> (and <see cref="LeanRound0.Origins"/>); off, native gets no buffer.
/// <paramref name="StructSize"/> is a TEST HOOK: the params size native is told, as a caller built against an older params version would (0 = the whole struct).
/// QSO-AP: <paramref name="QsoApMycall"/> and <paramref name="QsoApHiscall"/> are Pack28's four bytes of MyCall and HisCall (both set, or the QSO a-priori attempt is off); the daemon fills them from the QSO services' AP constraints, once per cycle.
/// </summary>
internal readonly record struct LeanCycleParams(
    int Threads, bool CqAp = false, int? BudgetMs = null, int MaxCandidates = 0,
    bool Rounds = false, int MaxRounds = 0, bool ResidualUngated = false, bool ResidualCandidates = false, int ExpireRound = 0,
    bool NoTierB = false, bool WantResidual = false, bool SkipFits = false, int InjectErrorRound = 0,
    bool Probe = false, int ProbeCapacity = LeanProbe.MaxRows,
    bool Thin = false, int TimeOsr = 0, int FreqOsr = 0,
    byte[]? QsoApMycall = null, byte[]? QsoApHiscall = null, bool PrimaryUngated = false, bool StartRetry = false, bool OsdRescue = false, bool OsdWeak = false, bool OsdRescueOrder3 = false,
    bool WantOrigin = false, int StructSize = 0)
{
    /// <summary>True when both callsigns are given (four bytes each): the native QSO-AP attempt runs.</summary>
    public bool QsoAp => QsoApMycall is { Length: 4 } && QsoApHiscall is { Length: 4 };
}

/// <summary>Where a lean result came from (the native <c>FTZ_TIER_*</c> values).</summary>
internal static class LeanTier
{
    /// <summary>Tier A: magnitude likelihoods, belief propagation, CRC.</summary>
    public const byte A = 0;

    /// <summary>Tier B: the coherent fallback's per-candidate body.</summary>
    public const byte B = 1;

    /// <summary>The CQ a-priori attempt.</summary>
    public const byte CqAp = 2;

    /// <summary>The QSO a-priori attempt (MyCall and HisCall forced).</summary>
    public const byte Qso = 3;

    /// <summary>The ordered-statistics rescue (OSD-RESCUE, FR-170): not yet gated by the managed side.</summary>
    public const byte Osd = 4;

    /// <summary>The provenance tag a tier carries on a published decode.</summary>
    public static ApKind ToApKind(byte tier) => tier == CqAp ? ApKind.Cq : tier == Qso ? ApKind.Qso : ApKind.None;
}

/// <summary>What the tier does not say about a lean result (the native <c>FTZ_ORIGIN_*</c> values, PATH-LOG).</summary>
internal static class LeanOrigin
{
    public const byte None = 0;
    public const byte StartCut = 1;
    public const byte OsdRescue = 2;
    public const byte OsdWeak = 3;

    /// <summary>A rescue word that needed exactly three flipped basis bits (FR-186).</summary>
    public const byte OsdRescue3 = 4;
}

/// <summary>
/// Mirror of the native <c>ftz_params_t</c> (<c>native/ftz_decoder/ftz_decoder.h</c>): ten 32-bit integers, 40 bytes. A zero field means the
/// primary pass's value (or "off") on the native side. Step 2d adds three pointers (the round-0 callback, its context and the residual buffer): 64 bytes.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzParamsWire
{
    public int StructSize;
    public int Threads;
    public int MinScore;
    public int MaxCandidates;
    public int LdpcIterations;
    public int Flags;
    public int BudgetMs;
    public int Reserved;
    public int MaxRounds;
    public int ExpireRound;
    public IntPtr Round0Callback;
    public IntPtr Round0Context;
    public IntPtr OutResidual;
    public int InjectErrorRound;
    public int Reserved2;
    public IntPtr Probe;
    // FINE-GRID (params version 7): thin (0 or 1), the grid's time and frequency oversampling (0 = 2), one spare. 96 bytes in all.
    public int Thin;
    public int TimeOsr;
    public int FreqOsr;
    public int Reserved3;
    // QSO-AP (params version 8): Pack28's four bytes of MyCall and HisCall, MSB-first, each read as one little-endian word (so the bytes sit in memory in order). 104 bytes in all.
    public uint ApMycall;
    public uint ApHiscall;
    // PATH-LOG (params version 9): NULL, or one byte per result (LeanOrigin). 112 bytes in all.
    public IntPtr OutOrigin;

    /// <summary><c>FTZ_FLAG_QSO_AP</c>.</summary>
    public const int FlagQsoAp = 256;

    /// <summary>Four bytes as the little-endian word whose memory layout is those bytes.</summary>
    internal static uint WordOf(byte[]? b) => b is { Length: >= 4 } ? (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24)) : 0u;

    /// <summary><c>FTZ_FLAG_PROBE</c>.</summary>
    public const int FlagProbe = 128;

    /// <summary><c>FTZ_FLAG_NO_TIER_B</c>.</summary>
    public const int FlagNoTierB = 32;

    /// <summary><c>FTZ_FLAG_SKIP_FITS</c>.</summary>
    public const int FlagSkipFits = 64;

    /// <summary><c>FTZ_FLAG_CQ_AP</c>.</summary>
    public const int FlagCqAp = 1;

    /// <summary><c>FTZ_FLAG_BUDGET</c>.</summary>
    public const int FlagBudget = 2;

    /// <summary><c>FTZ_FLAG_ROUNDS</c>.</summary>
    public const int FlagRounds = 4;

    /// <summary><c>FTZ_FLAG_RESIDUAL_UNGATED</c>.</summary>
    public const int FlagResidualUngated = 8;

    /// <summary><c>FTZ_FLAG_PRIMARY_UNGATED</c> (T1-ROUND0, FR-151).</summary>
    public const int FlagPrimaryUngated = 512;

    /// <summary><c>FTZ_FLAG_START_RETRY</c> (START-CUT, FR-167).</summary>
    public const int FlagStartRetry = 1024;

    /// <summary><c>FTZ_FLAG_OSD_RESCUE</c> (OSD-RESCUE, FR-170).</summary>
    public const int FlagOsdRescue = 2048;

    /// <summary><c>FTZ_FLAG_OSD_RESCUE_ORDER3</c> (OSD-RESCUE3, FR-185): acts only with <see cref="FlagOsdRescue"/>.</summary>
    public const int FlagOsdRescueOrder3 = 8192;

    /// <summary><c>FTZ_FLAG_OSD_WEAK</c> (OSD-WEAK, FR-176).</summary>
    public const int FlagOsdWeak = 4096;

    /// <summary><c>FTZ_FLAG_RESIDUAL_CANDS</c>.</summary>
    public const int FlagResidualCandidates = 16;
}

/// <summary>
/// XC-ROUND (shim 20260082): one cross-cycle detection to fit and subtract: the published frequency and dt of the detection and the 79 tones of its template. Numbers only.
/// </summary>
internal sealed record LeanXcDetection(float FreqHz, float Dt, byte[] Tones);

/// <summary>Mirror of the native <c>ftz_xc_t</c> (<c>native/ftz_decoder/ftz_decoder.h</c>): two 32-bit integers and four pointers, 40 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzXcWire
{
    public int StructSize, NDet;
    public IntPtr Tones, FreqHz, TimeS, Residual;
}

/// <summary>Mirror of the native <c>ftz_probe_row_t</c>: eighteen 32-bit fields, 72 bytes (<c>native/ftz_decoder/ftz_decoder.h</c> documents every field and code).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzProbeRowWire
{
    public int Kind, Round;
    public float FreqHz, TimeS, Amp, SuppDb;
    public int Score, Kept, Outcome, Gate, ACode, AUnsat, BCode, BUnsat, CqCode, CqUnsat;
    public int TimeSub, FreqSub;
}

/// <summary>Mirror of the native <c>ftz_probe_t</c>: three 32-bit fields, an overflow flag and the rows pointer (24 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzProbeWire
{
    public int StructSize, Cap, N, Overflow;
    public IntPtr Rows;
}

/// <summary>SUB-PROBE record kinds (the native <c>FTZ_PROBE_*</c>).</summary>
internal static class LeanProbe
{
    /// <summary>The worst case the native side can write without overflow (<c>FTZ_PROBE_MAX_ROWS</c>).</summary>
    public const int MaxRows = 3300;

    public const int Sub = 1, Cand = 2, Low = 3;

    /// <summary>The round number the probe rows and the per-result round tag carry for the XC round (<c>FTZ_XC_PROBE_ROUND</c>).</summary>
    public const int XcRound = 4;
}

/// <summary>
/// One SUB-PROBE row (test-only diagnostic, numbers only; no message text and no payload, HK-037). See <c>ftz_decoder.h</c> for the codes.
/// <see cref="Kind"/> is <see cref="LeanProbe.Sub"/>, <see cref="LeanProbe.Cand"/> or <see cref="LeanProbe.Low"/>. SUB: <see cref="Amp"/> and <see cref="SuppDb"/> (-999 = not measured).
/// CAND: <see cref="Score"/>, <see cref="Kept"/>, <see cref="Outcome"/> (FTZ_PO_*), <see cref="Gate"/> (FTZ_PG_*) and the stage columns. LOW: <see cref="Score"/> and
/// <see cref="Kept"/> as the reason (0 also in the round's CAND list, 1 below the floor, 2 cut by the cap).
/// </summary>
internal readonly record struct LeanProbeRow(
    int Kind, int Round, float FreqHz, float TimeS, float Amp, float SuppDb,
    int Score, int Kept, int Outcome, int Gate, int ACode, int AUnsat, int BCode, int BUnsat, int CqCode, int CqUnsat,
    int TimeSub = 0, int FreqSub = 0)
{
    internal static LeanProbeRow From(in FtzProbeRowWire w) => new(
        w.Kind, w.Round, w.FreqHz, w.TimeS, w.Amp, w.SuppDb, w.Score, w.Kept, w.Outcome, w.Gate, w.ACode, w.AUnsat, w.BCode, w.BUnsat, w.CqCode, w.CqUnsat, w.TimeSub, w.FreqSub);
}

/// <summary>Mirror of the native <c>ftz_round_stats_t</c>: ten 32-bit counts and nine 64-bit microsecond counters, 112 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzRoundWire
{
    public int NFits, NSubtracted, NFitNone, NFound, NKept, NTierA, NResults, NUngated, NFitSkipped, NFitEdge;
    public long SubWallUs, FitCpuUs, SumCpuUs;
    public long SpecWallUs, SpecCpuUs;
    public long SearchWallUs, SearchCpuUs;
    public long DecodeWallUs, DecodeCpuUs;
}

/// <summary>Mirror of the native <c>ftz_stats_t</c>: twenty 32-bit integers, fourteen 64-bit microsecond counters (192 bytes) and four <see cref="FtzRoundWire"/> (640 bytes in all).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FtzStatsWire
{
    public int StructSize;
    public int Error;
    public int NCandidates;
    public int NTierA;
    public int NResults;
    public int Threads;
    public int Abandoned;
    public int NRounds;
    public int NBEligible, NBAttempted, NBCrcValid, NBF1b, NBGated, NBPublished, NBEdge, NBSkipped;
    public int NCqAttempts, NCqDecodes;
    public int NUngated, HasResidual;
    public long SpectrogramWallUs, SpectrogramCpuUs;
    public long CandidatesWallUs, CandidatesCpuUs;
    public long TierAWallUs, TierACpuUs;
    public long TierBWallUs, TierBCpuUs;
    public long CqApWallUs, CqApCpuUs;
    public long UnpackWallUs, UnpackCpuUs;
    public long TotalWallUs, TotalCpuUs;
    public FtzRoundWire Round0, Round1, Round2, Round3;
    // QSO-AP (shim 20260084): 32 bytes, 672 in all. NStartRetry (START-CUT, FR-169) took the block's reserved int.
    public int NQsoAttempts, NQsoDecodes, NQsoMismatch, NStartRetry;
    public long QsoApWallUs, QsoApCpuUs;
    // OSD-RESCUE (shim 20260093): 32 bytes, 704 in all.
    public int NOsdAttempts, NOsdCrc, NOsdRows, ReservedOsd;
    public long OsdWallUs, OsdCpuUs;
    // OSD-WEAK (shim 20260094): 32 bytes, 736 in all.
    public int NOsdwAttempts, NOsdwCrc, ReservedOsdw0, ReservedOsdw1;
    public long OsdwWallUs, OsdwCpuUs;
}

/// <summary>
/// One round of the lean engine (step 2c; round 0 is the step-2b decode): counts and times only (HK-037). Times are microseconds: wall, and CPU summed
/// over the workers. <see cref="SubWallUs"/> is the whole subtract step (the fits and the sum into the residual); <see cref="FitCpuUs"/> is the fits' CPU
/// and <see cref="SumCpuUs"/> the sum's. Search is <c>ftx_find_candidates</c> and the patch rule; decode is tier A, tier B, CQ-AP and unpack.
/// </summary>
internal readonly record struct LeanRoundStats(
    int Fits, int Subtracted, int FitNone, int Found, int Kept, int TierA, int Results, int Ungated,
    long SubWallUs, long FitCpuUs, long SumCpuUs,
    long SpecWallUs, long SpecCpuUs, long SearchWallUs, long SearchCpuUs, long DecodeWallUs, long DecodeCpuUs)
{
    /// <summary>Step 2e: re-encodable results the fit-skip rule left unfitted in this round's subtract step.</summary>
    public int FitSkipped { get; init; }

    /// <summary>#328: fits of this round that were subtracted at an edge position (the signal starts before the window or ends after it).</summary>
    public int FitEdge { get; init; }

    /// <summary>The subtract step's CPU: the fits plus the sum.</summary>
    public long SubCpuUs => FitCpuUs + SumCpuUs;

    internal static LeanRoundStats From(in FtzRoundWire r) => new(
        r.NFits, r.NSubtracted, r.NFitNone, r.NFound, r.NKept, r.NTierA, r.NResults, r.NUngated,
        r.SubWallUs, r.FitCpuUs, r.SumCpuUs, r.SpecWallUs, r.SpecCpuUs, r.SearchWallUs, r.SearchCpuUs, r.DecodeWallUs, r.DecodeCpuUs)
    {
        FitSkipped = r.NFitSkipped,
        FitEdge = r.NFitEdge,
    };
}

/// <summary>
/// The lean engine's per-cycle aggregates (DR-2): per-stage wall and CPU time, the candidate and per-tier counts, the effective thread count,
/// the abandoned flag and the native error code. Counts and times only; never message text (HK-037).
/// </summary>
internal readonly record struct LeanCycleStats(
    int Error,
    int Candidates,
    int TierADecodes,
    int Results,
    int Threads,
    bool Abandoned,
    long SpectrogramWallUs, long SpectrogramCpuUs,
    long CandidatesWallUs, long CandidatesCpuUs,
    long TierAWallUs, long TierACpuUs,
    long UnpackWallUs, long UnpackCpuUs,
    long TotalWallUs, long TotalCpuUs)
{
    /// <summary>The native error codes of <c>ftz_decoder.h</c>.</summary>
    public const int Ok = 0, ErrArg = -1, ErrNoMem = -2, ErrFault = -3, ErrBadAudio = -4, ErrParam = -5;

    /// <summary>Tier B: candidates that failed tier A and were eligible.</summary>
    public int TierBEligible { get; init; }
    /// <summary>Tier B: of those, run (not skipped by the budget).</summary>
    public int TierBAttempted { get; init; }
    /// <summary>Tier B: attempted with a CRC-valid output.</summary>
    public int TierBCrcValid { get; init; }
    /// <summary>Tier B: CRC-valid with a payload tier A did not produce (F1b computed).</summary>
    public int TierBF1b { get; init; }
    /// <summary>Tier B: of those, F1b at most T1.</summary>
    public int TierBGated { get; init; }
    /// <summary>Tier B: rows in the output.</summary>
    public int TierBPublished { get; init; }
    /// <summary>Tier B: attempted rows whose estimate sits on a window edge.</summary>
    public int TierBEdge { get; init; }
    /// <summary>Tier B: eligible candidates the budget kept from being attempted.</summary>
    public int TierBSkipped { get; init; }
    /// <summary>CQ-AP attempts.</summary>
    public int CqApAttempts { get; init; }
    /// <summary>CQ-AP rows in the output.</summary>
    public int CqApDecodes { get; init; }
    /// <summary>QSO-AP attempts (candidates that failed tier A and tier B, with MyCall and HisCall armed).</summary>
    public int QsoApAttempts { get; init; }
    /// <summary>QSO-AP rows in the output.</summary>
    public int QsoApDecodes { get; init; }
    /// <summary>CRC-valid QSO-AP words the consistency guard dropped (a forced bit came out different).</summary>
    public int QsoApMismatch { get; init; }
    /// <summary>QSO-AP wall time, microseconds.</summary>
    public long QsoApWallUs { get; init; }
    /// <summary>QSO-AP CPU time summed over the workers, microseconds (included in the total).</summary>
    public long QsoApCpuUs { get; init; }
    /// <summary>Tier B wall time, microseconds.</summary>
    public long TierBWallUs { get; init; }
    /// <summary>Tier B CPU time summed over the workers, microseconds.</summary>
    public long TierBCpuUs { get; init; }
    /// <summary>CQ-AP wall time, microseconds.</summary>
    public long CqApWallUs { get; init; }
    /// <summary>CQ-AP CPU time summed over the workers, microseconds.</summary>
    public long CqApCpuUs { get; init; }
    /// <summary>Step 2c: subtract-and-retry rounds run (0 to 3).</summary>
    public int RoundsRun { get; init; }
    /// <summary>Step 2c: residual tier-B rows published only because the ungating is on.</summary>
    public int Ungated { get; init; }
    /// <summary>START-CUT (FR-169): published decodes that came from the round-0 retry.</summary>
    public int StartRetryDecodes { get; init; }
    /// <summary>OSD-RESCUE (FR-174): candidates the rescue tried.</summary>
    public int OsdAttempts { get; init; }
    /// <summary>OSD-RESCUE: of those, candidates that gave a CRC-valid word.</summary>
    public int OsdCrcValid { get; init; }
    /// <summary>OSD-RESCUE: rows native returned, before the gate.</summary>
    public int OsdRows { get; init; }
    /// <summary>OSD-RESCUE wall time, microseconds.</summary>
    public long OsdWallUs { get; init; }
    /// <summary>OSD-RESCUE CPU time summed over the workers, microseconds (included in the total).</summary>
    public long OsdCpuUs { get; init; }
    /// <summary>OSD-WEAK (FR-177): candidates tried.</summary>
    public int OsdWeakAttempts { get; init; }
    /// <summary>OSD-WEAK: of those, candidates that gave a CRC-valid word.</summary>
    public int OsdWeakCrcValid { get; init; }
    /// <summary>OSD-WEAK wall time, microseconds.</summary>
    public long OsdWeakWallUs { get; init; }
    /// <summary>OSD-WEAK CPU time summed over the workers, microseconds (included in the total).</summary>
    public long OsdWeakCpuUs { get; init; }
    /// <summary>Step 2c: per round, index 0 (round 0) to 3; empty for a cycle that never reached the native call.</summary>
    public LeanRoundStats[] Rounds { get; init; } = [];

    /// <summary>Step 2e: signals the fit-skip rule left unfitted, over rounds 1 to 3.</summary>
    public int S3FitSkipped => Rounds.Skip(1).Sum(r => r.FitSkipped);
    /// <summary>#328: edge fits over rounds 1 to 3 (for a cross-cycle round's stats, its one round).</summary>
    public int S3FitEdge => Rounds.Skip(1).Sum(r => r.FitEdge);
    /// <summary>The CPU of every round's fits (the subtract step), microseconds: the S3 cost of fitting.</summary>
    public long S3FitCpuUs => Rounds.Skip(1).Sum(r => r.FitCpuUs);
    /// <summary>The CPU of every round's candidate search (<c>ftx_find_candidates</c> and the patch rule), microseconds.</summary>
    public long S3SearchCpuUs => Rounds.Skip(1).Sum(r => r.SearchCpuUs);
    /// <summary>The CPU of every round's decode (tier A, B, CQ-AP, unpack), microseconds.</summary>
    public long S3DecodeCpuUs => Rounds.Skip(1).Sum(r => r.DecodeCpuUs);
    /// <summary>The CPU of every round's sum into the residual and re-spectrogram, microseconds.</summary>
    public long S3OtherCpuUs => Rounds.Skip(1).Sum(r => r.SumCpuUs + r.SpecCpuUs);
    /// <summary>The wall time of all of S3 (rounds 1 to 3), microseconds.</summary>
    public long S3WallUs => Rounds.Skip(1).Sum(r => r.SubWallUs + r.SpecWallUs + r.SearchWallUs + r.DecodeWallUs);
    /// <summary>The CPU of all of S3 (rounds 1 to 3), microseconds.</summary>
    public long S3CpuUs => S3FitCpuUs + S3SearchCpuUs + S3DecodeCpuUs + S3OtherCpuUs;

    /// <summary>A stats record for a cycle that never reached the native call (used by test doubles and the error paths).</summary>
    public static LeanCycleStats None(int error = 0) =>
        new(error, 0, 0, 0, 0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Builds the record from the native struct.</summary>
    internal static LeanCycleStats From(in FtzStatsWire s) => new(
        s.Error, s.NCandidates, s.NTierA, s.NResults, s.Threads, s.Abandoned != 0,
        s.SpectrogramWallUs, s.SpectrogramCpuUs, s.CandidatesWallUs, s.CandidatesCpuUs,
        s.TierAWallUs, s.TierACpuUs, s.UnpackWallUs, s.UnpackCpuUs, s.TotalWallUs, s.TotalCpuUs)
    {
        TierBEligible = s.NBEligible, TierBAttempted = s.NBAttempted, TierBCrcValid = s.NBCrcValid, TierBF1b = s.NBF1b, TierBGated = s.NBGated,
        TierBPublished = s.NBPublished, TierBEdge = s.NBEdge, TierBSkipped = s.NBSkipped,
        CqApAttempts = s.NCqAttempts, CqApDecodes = s.NCqDecodes,
        QsoApAttempts = s.NQsoAttempts, QsoApDecodes = s.NQsoDecodes, QsoApMismatch = s.NQsoMismatch, QsoApWallUs = s.QsoApWallUs, QsoApCpuUs = s.QsoApCpuUs,
        TierBWallUs = s.TierBWallUs, TierBCpuUs = s.TierBCpuUs, CqApWallUs = s.CqApWallUs, CqApCpuUs = s.CqApCpuUs,
        RoundsRun = s.NRounds, Ungated = s.NUngated, StartRetryDecodes = s.NStartRetry,
        OsdAttempts = s.NOsdAttempts, OsdCrcValid = s.NOsdCrc, OsdRows = s.NOsdRows, OsdWallUs = s.OsdWallUs, OsdCpuUs = s.OsdCpuUs,
        OsdWeakAttempts = s.NOsdwAttempts, OsdWeakCrcValid = s.NOsdwCrc, OsdWeakWallUs = s.OsdwWallUs, OsdWeakCpuUs = s.OsdwCpuUs,
        Rounds = [LeanRoundStats.From(in s.Round0), LeanRoundStats.From(in s.Round1), LeanRoundStats.From(in s.Round2), LeanRoundStats.From(in s.Round3)],
    };
}

/// <summary>
/// What one <c>ftz_decode_cycle</c> call returned: the results (already sorted by the native side; every result the call had written when it
/// stopped, also on an error) and the statistics. <see cref="LeanCycleStats.Error"/> is non-zero when the native call reported an error.
/// </summary>
internal readonly record struct LeanCycleOutcome(Ft8NativeResult[] Results, LeanCycleStats Stats)
{
    /// <summary>The tier of each result (<see cref="LeanTier"/>), index-aligned with <see cref="Results"/>; empty means every result is tier A.</summary>
    public byte[] Tiers { get; init; } = [];

    /// <summary>The round (0 to 3) in which each result was found, index-aligned with <see cref="Results"/>; empty means every result is round 0.</summary>
    public byte[] Rounds { get; init; } = [];

    /// <summary>PATH-LOG: the <see cref="LeanOrigin"/> of each result, index-aligned with <see cref="Results"/>; empty unless <see cref="LeanCycleParams.WantOrigin"/> was set.</summary>
    public byte[] Origins { get; init; } = [];

    /// <summary>
    /// Step 2d: the residual buffer as of the last subtraction made (180 000 samples, the conditioned audio less every fitted signal), or <c>null</c> when the cycle
    /// subtracted nothing, a fit round was stopped, or none was asked for. Results found in the last round are NOT subtracted from it.
    /// </summary>
    public float[]? Residual { get; init; }

    /// <summary>SUB-PROBE (test-only): the probe rows, in the order the native call wrote them; empty unless <see cref="LeanCycleParams.Probe"/> was set.</summary>
    public LeanProbeRow[] ProbeRows { get; init; } = [];

    /// <summary>SUB-PROBE: true when the probe buffer was too small and rows were dropped (the rows that fit are in <see cref="ProbeRows"/>).</summary>
    public bool ProbeOverflow { get; init; }
}

/// <summary>
/// Step 2d: what the native engine hands over right after round 0 is unpacked, before round 1 starts: round 0's results and their tiers. It is a copy; the native
/// call goes on while the consumer holds it.
/// </summary>
internal sealed record LeanRound0(Ft8NativeResult[] Results, byte[] Tiers)
{
    /// <summary>PATH-LOG: the <see cref="LeanOrigin"/> of each result; empty unless <see cref="LeanCycleParams.WantOrigin"/> was set.</summary>
    public byte[] Origins { get; init; } = [];
}
