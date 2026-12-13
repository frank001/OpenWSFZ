**User-facing:** yes (a new decoder setting, on by default since the Captain's decision of 2026-12-12; an explicit false turns it off)

## Why

Strong signals that lean finds but cannot decode (#347) are often missing their start: the first sync block is absent in 29 % of isolated strong misses against 6 % of clean decodes (night `20261205_2153`, one night, one band). On the desk, zeroing the LLRs of the first 4, 8, 12, 16 or 20 data symbols and running BP again recovered 54 of 724 such misses, with at most about 6 to 12 false decodes a night (an upper figure from 2 events in 20,000 noise positions). Architect spec `qa/rr-study/2026-12-12-1310-architect-to-qa-spec-start-cut-retry.md`; the Captain chose it on 2026-12-12.

## What Changes

- **Native.** A new flag `FTZ_FLAG_START_RETRY = 1024`. Round 0 only: a candidate with sync score at or above 14 on which tier A failed is retried with the first n data symbols' LLRs set to zero, n = 4, 8, 12, 16, 20. The first CRC-valid, non-all-zero word is that candidate's tier-A result.
- **Count.** `n_start_retry` (published decodes only), in the lean stats and the lean log line.
- **Config.** `decoder.startCutRetry` (bool, default **true**, the Captain's decision of 2026-12-12), reaching both round-0 call sites.
- Shim number bump, `VERSION` 1.17 to 1.18, FR-167 to FR-169.

## Out of scope

OSD (not buildable as tested, GATE-SEP); the 25-point position search; residual rounds; changing T1, tier B, CQ-AP, QSO-AP or the cross-cycle stage; any change to the native code for the default (made ON by the Captain on 2026-12-12, after the replay).

## Capabilities

### New Capabilities
- `start-cut-retry`: the round-0 retry, its config key and its count.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/ftz_decoder.{h,c}`, `native/ft8_lib_build/patched/ft8/decode.c` (the tier-A retry), the shim version files and rebuilt binaries, `src/OpenWSFZ.Ft8/Interop/{LeanCycle,Ft8LibInterop}.cs`, `src/OpenWSFZ.Ft8/Ft8Decoder.cs`, `src/OpenWSFZ.Abstractions/DecoderConfig.cs`, `src/OpenWSFZ.Daemon/Program.cs`, tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
