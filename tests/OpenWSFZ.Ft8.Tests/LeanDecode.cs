using OpenWSFZ.Ft8.Interop;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// Test-only: one lean decode of a cycle (round 0 only, no CQ-AP, two workers) returning the native results. REMOVE-CLASSIC: tests of behaviour the lean engine
/// shares with the removed classic decoder (the session hash table, the encoder fixtures) decode through the one native entry that is left.
/// </summary>
internal static class LeanDecode
{
    public static Ft8NativeResult[] All(float[] pcm)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, false, null, 0)).Results;
}
