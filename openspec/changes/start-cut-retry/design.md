## Context

Code references are to `main` `86dd31af`. Tier A is `ftz_tier_a_item` (`native/ftz_decoder/ftz_decoder.c:396`), one call per candidate on the worker pool, calling `ftx_decode_candidate_tier_a` (`patched/ft8/decode.c:825`): extract, degenerate guard, normalise, BP, CRC-14. Data symbol `k` (0..57) is LLR bits `3k..3k+2`.

QA's (k) on the Architect spec, checked in the code:

- The probe's CAND score is `cand->score` (`ftz_decoder.c:1487`), so the threshold 14 is on the same scale as `cands[i].score`.
- `ftz_cycle_t` has no round number; `cyc` is filled per round (`:1497`).
- The two round-0 call sites are the full cycle (`Ft8Decoder.cs` near `:690`) and the partial pass (near `:964`); the wire flag is set at `Ft8LibInterop.cs:851` and `:1018`.
- Bit 1024 is free.

## Decisions

- **D1. The retry lives with tier A.** A field on `ftz_cycle_t` (set only when `round == 0` and the flag is on) makes `ftz_tier_a_item` call the retry after tier A fails on an eligible candidate. It inherits the pool, needs no new job and no shared state.
- **D2. Zero before normalising.** The retry is `ftx_decode_candidate_tier_a` with bits `0..3n-1` set to 0 between extraction and the degenerate guard, so guard, normalisation, BP and CRC see the cut vector. That is how the desk measured it. Prefer one function with an `n` argument (0 = today) over a copy.
- **D3. The all-zero word is not a result (QA (k)).** It passes CRC-14. The desk discarded it and went on to the next `n`; the native retry SHALL do the same.
- **D4. From then on it is a tier-A decode.** `ok_a[i] = 1`, payload in `msgs[i]`: de-duplication, tier B's `known` list, SNR, publishing all unchanged.
- **D5. Eligibility is a pure function** (score and flag in, yes or no out), exported for tests like `ftz_fit_needed`, so the threshold can be tested without building a signal with an exact score.
- **D6. No deadline check.** Tier A has none; the expected cost is about 25 ms of CPU a cycle. The replay reports CPU.
- **D7. No probe-row change.** The probe row layout stays; the count goes into the cycle stats and the log line. If the stats struct needs a field, its managed mirror changes with it.

## Risks

- **False decodes.** The desk figure is from random noise positions, not lean's candidates. The replay's no-trace count is the measurement; the Captain decided on 2026-12-12, after the replay and the CALL-CHECK and T-GRID checks: default on.
- **A retried word can be a real neighbour** already decoded elsewhere; the existing de-duplication covers it (test T4).
- **T2 can pass for the wrong reason** if tier A decodes the cut signal anyway: the flag-off half must show no decode.
