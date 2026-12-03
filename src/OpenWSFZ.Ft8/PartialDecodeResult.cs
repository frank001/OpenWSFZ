using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Ft8;

/// <summary>decodes-before-slot-end (FR-127): what the partial pass returned (<see cref="Ft8Decoder.DecodePartialAsync"/>).</summary>
/// <param name="Rows">The mapped rows, by the same rules as batch 1.</param>
/// <param name="CpuMs">The native call's CPU time, in milliseconds.</param>
/// <param name="Failed">The native call reported an error; <paramref name="Rows"/> holds what it had written.</param>
public sealed record PartialDecodeResult(IReadOnlyList<DecodeResult> Rows, double CpuMs, bool Failed);
