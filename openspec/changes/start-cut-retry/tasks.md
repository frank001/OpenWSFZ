## 1. Tests first (each able to fail; `Q`-prefix calls only; test names start with their FR id for gate G3)

Confirm FR-167 to FR-169 are free in `origin/main`'s `REQUIREMENTS.md` (the last is FR-166); otherwise use the next three and tell QA.

- [x] 1.1 **T1 (FR-167) flag off.** Existing tests stay green and unedited; with the flag clear the outputs equal the current build's on the existing vectors.
- [x] 1.2 **T2 (FR-167, FR-169) flag on.** A synthetic signal with its first 12 data symbols replaced by noise, at a level where tier A fails: flag off, not decoded; flag on, decoded with the true message and `n_start_retry` = 1. The test asserts BOTH halves.
- [x] 1.3 **T3 (FR-167) eligibility.** The pure eligibility function: score 13 no, 14 yes, flag clear no, round above 0 no (design D5).
- [x] 1.4 **T4 (FR-167) tier A succeeds.** Flag on: same result, no duplicate, `n_start_retry` = 0.
- [x] 1.5 **T5 (FR-168) config.** Absent key false; true and false round-trip (file and POST overlay); a change reaches the decoder before the next cycle; the request carries the flag at both call sites (mirror the `coherentFallbackPrimaryUngated` tests).
- [x] 1.6 **(FR-167) all-zero.** The all-zero payload is refused (design D3), tested where it can be forced.

## 2. Implementation

- [x] 2.1 `FTZ_FLAG_START_RETRY = 1024` and `FTZ_START_RETRY_MIN_SCORE = 14` in `ftz_decoder.h`; the retry (design D1 to D4) and the eligibility function (D5).
- [x] 2.2 `n_start_retry` in the stats, the managed mirror and the lean log line (D7).
- [x] 2.3 Managed: `LeanCycleParams` member, wire flag, `Ft8Decoder` setter and read-back, both call sites, `DecoderConfig` key (default false), `Program.cs` start and config-change wiring.
- [x] 2.4 Shim bump (next after the one on `main`), rebuild the Windows DLL and the Linux `.so` (glibc floor check), `VERSION` 1.17 to 1.18 (commit before G9b reads it), the version sentence in `README.md` and `REQUIREMENTS.md` (G9a).
- [x] 2.5 `REQUIREMENTS.md`: FR-167 to FR-169 and the traceability rows.
- [x] 2.6 Commit locally; do not push. Do NOT run ASan/UBSan/fuzz locally.

## 3. Not the Developer's (QA)

- [x] 3.1 HK-039 review record (checks that T2's flag-off half really fails tier A); `pre_merge_check` once in a new scratch worktree.
- [x] 3.2 The one replay: night `20261205_2153` on our capture, whole night in order, the new build with the flag OFF and ON. Report matched gained and lost (all SNRs and above -10 dB), the ours-only rise split into WSJT-X-has-the-text and no-trace, `n_start_retry`, CPU-s per cycle and `last_p95`. No bar; the Captain sets the default.
- [ ] 3.3 One combined PR with the day's study records; the Captain's go before any push.
