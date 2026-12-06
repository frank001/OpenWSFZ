**User-facing:** yes (a new decoder setting, off by default; nothing changes unless the operator or the Captain turns it on)

## Why

STRONG-MISS (lean), T1-DESK (Architect ruling `qa/rr-study/2026-12-06-1631-architect-ruling-strong-miss-lean-t1-desk.md`, QA report `2026-12-06-1630-qa-to-architect-strong-miss-lean-t1-desk-result.md`): on night `20261205_2153`, 1,365 round-0 tier-B decodes were CRC-valid but dropped by the F1b gate (`CF_T1_DB`, 17.55 dB). **1,319 (96.6 %) are exactly WSJT-X's message at that position**; 1,134 of those duplicate a message lean already published, and **186 are messages lean never published** (113 above 0 dB); 28 match no WSJT-X decode (45 counting 17 not reproduced). No sync-score cut separates the 28.

The gate is already off on residual rounds by default (`decoder.coherentFallbackResidualUngated`, COH-GATE-G). Round 0 has no equivalent switch.

## What Changes

- **R1 (native).** A new flag `FTZ_FLAG_PRIMARY_UNGATED = 512` (the next free bit): with it set, round 0 takes a `FTZ_B_GATED_OUT` tier-B row exactly as a residual round does with `FTZ_FLAG_RESIDUAL_UNGATED`: accepted, marked `ungated`, and counted as decoded in the fail list. Flag off: round 0 is byte-identical to today. T1's value, tier A, CQ-AP/QSO-AP, the cross-cycle stage and the residual flag are unchanged.
- **R2 (config and plumbing).** A new key `decoder.coherentFallbackPrimaryUngated` (bool, **default true**: the Captain chose "ON as built" after the whole-night OFF/ON replay, 2026-12-06; the first build had it false, pending that decision), beside its sibling: `DecoderConfig`, a setter and read-back on `Ft8Decoder`, the start and config-change wiring in `Program.cs`, and the flag into the lean request at both call sites. **QA's (k): round 0 runs whatever the audio mode, so the key applies unconditionally** (the sibling's `bothAudio` condition exists because residual rounds read the residual audio), except `decoder.effort = fast`, where tier B does not run at all.
- **R3 (visibility).** A round-0 ungated row is counted by the counters that already count a residual ungated row (`st->n_ungated`, the round's `n_ungated`, the `ungated=` field of the `s3` log line). No new UI, no struct change.
- Shim version bump (the next after 20260089), `VERSION` bump per `check_version_bump.py`, FR-151 to FR-153.

## Out of scope

Changing T1's value; making the flag default true (the Captain's call after the numbers); the 28 no-match rows (nothing separates them); any decoder lever other than this one.

## Capabilities

### New Capabilities
- `t1-round0-ungated`: the round-0 ungating flag, its config key, and its visibility.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/ftz_decoder.h` (the flag), `native/ftz_decoder/ftz_decoder.c` (the take rule at round 0 and the fail list), `src/OpenWSFZ.Ft8/Native/ft8_shim.h` and `Ft8LibInterop.cs` (shim version), `src/OpenWSFZ.Ft8/Interop/LeanCycle.cs` (the request member), `src/OpenWSFZ.Ft8/Ft8Decoder.cs`, `src/OpenWSFZ.Abstractions/DecoderConfig.cs`, `src/OpenWSFZ.Daemon/Program.cs`, tests in `tests/OpenWSFZ.Ft8.Tests`, `Daemon.Tests` and `Config.Tests`, `REQUIREMENTS.md`, `VERSION`. Privacy (NFR-021): `Q`-prefix calls only. QA runs one whole-night replay (flag OFF against ON); the Captain sets the default.
