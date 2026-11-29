namespace OpenWSFZ.Ft8.Interop;

/// <summary>
/// Production implementation of <see cref="IFt8NativeInterop"/> that
/// delegates to the static <see cref="Ft8LibInterop"/> P/Invoke binding.
///
/// <para>
/// Sealed and stateless — safe to share as a static singleton.
/// </para>
/// </summary>
internal sealed class Ft8NativeInteropAdapter : IFt8NativeInterop
{


    public int GetHashTableRejectCount()
        => Ft8LibInterop.GetHashTableRejectCount();

    public int GetH12DisplayingCount() => Ft8LibInterop.GetH12DisplayingCount();
    public int GetH12AmbiguousCount()  => Ft8LibInterop.GetH12AmbiguousCount();
    public int GetH12DivergentCount()  => Ft8LibInterop.GetH12DivergentCount();
    public int GetH12SuppressedCount() => Ft8LibInterop.GetH12SuppressedCount();

    public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax)
        => Ft8LibInterop.SetDecodeParams(kMinScorePass2, osdCorrThreshold, osdNhardMax);

    public void SetOsdSignFix(int enabled) => Ft8LibInterop.SetOsdSignFix(enabled);

    public int GetOsdSignFix() => Ft8LibInterop.GetOsdSignFix();

    public (int[] Nhard, float[] CorrNorm, int[] Depth, int[] Batch, int TotalAccepts, int[] RejectNhard, int[] RejectCorr)
        GetLastOsdDiag(int passCapacity) => Ft8LibInterop.GetLastOsdDiag(passCapacity);

    public (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(
        float[] pcm, int coarseFreqHz, float coarseTimeOffsetS)
        => Ft8LibInterop.RefineCandidate(pcm, coarseFreqHz, coarseTimeOffsetS);

    public float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS)
        => Ft8LibInterop.CoherentLlrAt(pcm, freqHz, timeOffsetS);

    public byte[] EncodeMessage(string message)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones;
    }

    public (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm)
        => Ft8LibInterop.SubfeasComputeAnalytic(pcm);

    public (int ReturnCode, float[] Shat) SubfeasFitSignal(
        float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag)
        => Ft8LibInterop.SubfeasFitSignal(xARe, xAIm, tones, decodedDtS, decodedFreqHz, cancelFlag);

    public void SubfeasPoolConfigure(int bound) => Ft8LibInterop.SubfeasPoolConfigure(bound);

    public void SubfeasPoolShutdown() => Ft8LibInterop.SubfeasPoolShutdown();

    public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request) => Ft8LibInterop.DecodeLeanCycle(pcm, request);

    public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0) => Ft8LibInterop.DecodeLeanCycle(pcm, request, onRound0);

    public LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
        => Ft8LibInterop.DecodeLeanXcRound(pcm, request, residual, detections);

    public void LeanShutdown() => Ft8LibInterop.LeanShutdown();

    public void SetDiagnosticsEnabled(bool enabled) => Ft8LibInterop.SetDiagnosticsEnabled(enabled);

    public int HashStateSize() => Ft8LibInterop.HashStateSize();

    public void HashStateSave(byte[] buffer) => Ft8LibInterop.HashStateSave(buffer);

    public void HashStateRestore(byte[] buffer) => Ft8LibInterop.HashStateRestore(buffer);

}
