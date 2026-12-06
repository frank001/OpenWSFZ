## 1. Tests first (each able to fail; `Q`-prefix calls only; test names start with their FR id for gate G3)

Confirm FR-151 to FR-153 are free in `origin/main`'s `REQUIREMENTS.md` (the last on `main` is FR-150; confirmed free); otherwise use the next three and tell QA.

- [x] 1.1 **T1 (FR-151) flag off.** Round 0 accepts only `NEW_GATED`; a `GATED_OUT` row is not published and is in the fail list. The existing tests stay green and unedited.
- [x] 1.2 **T2 (FR-151) flag on.** A `GATED_OUT` round-0 row is published and marked `ungated`; in the fail list it counts as decoded; the round-0 `n_ungated` and the total `n_ungated` rise by one (FR-153). See design D4 for the fixture.
- [x] 1.3 **T3 (FR-152) config.** Key absent: **true** (the Captain's decision after the replay; the first build had false); explicit true and false round-trip (file and POST overlay); a change reaches the decoder before the next cycle; the request carries the flag when true and `effort` is not `fast`, in every `coherentFallbackAudio` mode (mirror the sibling's tests).
- [x] 1.4 **T4 (FR-151) both flags on.** No row is published twice: the per-cycle text de-duplication still removes duplicates.

## 2. Implementation

- [x] 2.1 `FTZ_FLAG_PRIMARY_UNGATED = 512` in `ftz_decoder.h`; the take rule and the fail list in `ftz_decoder.c` (design D1, D2). Flag off: byte-identical.
- [x] 2.2 Managed: `LeanCycleParams` member, wire flag, `Ft8Decoder` setter and read-back, both call sites (`Ft8Decoder.cs` near `:673` and `:947`), `DecoderConfig` key (default false in the first build, TRUE after the Captain's decision: see 1.3), `Program.cs` start and config-change wiring (near `:895`, `:982`).
- [x] 2.3 Shim version bump (the next after 20260089; `ft8_shim.h`, `Ft8LibInterop.cs`, `libft8.version.txt`), rebuild the Windows DLL and the Linux `.so` (WSL Debian, glibc floor check); `VERSION` bump (commit before G9b reads it); update the version sentence in `README.md` and `REQUIREMENTS.md` (G9a).
- [x] 2.4 `REQUIREMENTS.md`: FR-151 to FR-153 and the traceability rows; no radio maker or model names.
- [ ] 2.5 Commit locally; do not push. Do NOT run ASan/UBSan/fuzz locally.

## 3. Not the Developer's (QA)

- [ ] 3.1 HK-039 review record; `pre_merge_check` once in a new scratch worktree.
- [ ] 3.2 The one replay (spec section 1.4): the whole night `20261205_2153` on our capture, in order, the new build with the flag OFF and with it ON (each about 27 min). Report: matched rows gained and lost (all SNRs and above 0 dB); the ours-only rise split into (i) text WSJT-X decoded anywhere in that cycle and (ii) no trace; the number of round-0 ungated rows published; CPU-s per cycle and `last_p95` for both arms. Reference (no bar): about +186 matched and at most 28 (45) no-trace. The Captain sets the default.
- [ ] 3.3 One combined PR carrying the probe, T1-DESK and this spec's rulings; the Captain's go before any push.
