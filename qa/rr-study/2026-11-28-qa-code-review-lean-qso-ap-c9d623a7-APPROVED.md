# QA code review: QSO-AP in lean, Developer commit c9d623a7

Reviewed-commit: c9d623a7709eceacff574c3eb1b427e860e2fd36
Verdict: APPROVED (notes below)

Base `e314b793` (`qa/sprint-qso-ap`). 18 files, +1,048/-30. Spec: `docs/decoder-rebuild/spec-qso-ap.md` (`cc708d54`); task `dev-tasks/2026-11-28-lean-qso-ap.md`. Shim 20260084.

## What I read (the whole `native/` and `src/` diff)

- **Extra, never instead** (`ftz_decoder.c`, step 4a): QSO-AP runs on the candidates CQ-AP would, those that failed tier A and have no CRC-valid tier-B output, before CQ-AP, in the same loop of every round; tier A, tier B and CQ-AP are untouched. Hit precedence A, B, QSO, CQ; CQ-AP skips a candidate QSO-AP decoded (`!q_ok[i]`). A decoded QSO candidate is excluded from the residual fail list.
- **One core, no copy:** `ftz_qso_item` calls `ftx_decode_candidate_cq_ap` (normalise, force at 1.01 x the largest other |LLR|, BP only, the degenerate skip) with a second force array; the pattern builder uses the CQ-AP convention (0 / 1 / 2).
- **Pattern = classic's:** payload bits 0-27 (MyCall) and 29-56 (HisCall), MSB-first from Pack28's four bytes (compared with `ft8_shim.c` 1895-1950); ipa, ipb and i3 unforced; either side alone is not armed (managed side needs both to pack, as the QSO services do).
- **Guard:** `ftz_qso_guard_ok` checks every forced position; a CRC-valid word that differs is dropped into `q_mis`, counted as `n_qso_mismatch`.
- **Every round incl. XC:** `ftz_xc_round` goes through `ftz_entry` and the same `ftz_decode_cycle_impl`, so the flag and bytes apply there; the managed side adds the XC round's counts to the cycle's log line.
- **Budget:** eligible and never attempted sets `abandoned` and `round_incomplete`, as CQ-AP does. Counters: attempts, decodes (decremented when a stronger duplicate replaces the row), mismatch; `total_cpu_us` includes `qso_ap_cpu_us`.
- **Contract:** params version 8, flag 256, `ap_mycall[4]` / `ap_hiscall[4]` carried as two little-endian words (memory order = byte order); a caller with `struct_size` < the new size gets the flag cleared. Stats struct 672 bytes, new block appended at the end. `FTZ_TIER_QSO` 3, `ApKind.Qso` 2 (`None` 0, `Cq` 1 unchanged); probe codes 16 and 17. Allocations (five new arrays) are NULL-checked and freed.
- **Managed:** one volatile read of `_apConstraints` per cycle, passed to the lean call and the XC round; `LeanTier.ToApKind` at all four mapping sites; the `lean:` log line carries `qso-ap attempts decodes mismatch` only when armed, counts only. PSK Reporter: no code change, the `ap=` exclusion stays `Cq` only; a `Qso` decode is uploaded (the Captain's decision, 2026-11-28).

## What I re-ran (clean checkout of the exact commit, Release, one project at a time)

- `dotnet test tests/OpenWSFZ.Ft8.Tests`: **Passed 950, Failed 0** (7 m 24 s).
- `dotnet test tests/OpenWSFZ.Daemon.Tests`: **Passed 964, Failed 0** (22 s).
- Not re-run by me: Config 237, Web 464, the JS runner 144 (the diff touches none of them; the Developer's counts stand as reported), the Ft8 run at 4 processors (Developer: 950).
- `git diff --stat` shows no `qa/` file changed by the Developer; the harness is mine.

## Notes (none blocks)

1. **No gain on-grid.** On a signal exactly on the search grid the Developer's sweep gave zero gain (114 against 114): tier B already decodes those. The committed sweep uses off-grid frequencies (as real signals are): totals 86 unarmed against 99 armed over -24 to -16 dB, 14 rows tagged QSO; armed >= unarmed at every SNR; the best SNR is -19 dB (13 against 19 of 20). The gain is real but modest, and it is the evidence for QAP-1 only for off-grid signals.
2. **The guard is proved on a crafted LLR vector and on its predicate, not from audio.** `qso_mismatch` stayed 0 in every audio run, so the cycle-level counter is not exercised from audio (QAP-5 untested there). Acceptable: the predicate is pure and covered bit by bit.
3. **The new block in `native/ftz_decoder/tests/ftz_fuzz.c` (QSO-AP determinism and the outcome range) has not been run by anyone.** The Captain's word of 2026-11-28: skip the fuzz block; no ASan, UBSan or fuzz run is made on this branch. It is not exercised until the weekly workflow runs it on `main` (first scheduled run: Saturday 03:00 UTC).
4. **Binaries:** `libft8.dll` and the Linux `libft8.so` are rebuilt by the Developer (win-x64 SHA-256 `a4c3bf44...5b05`, linux-x64 `235950ef...a8f1d`); the macOS `.dylib` is not (CI's recipe builds it, and the post-merge binaries PR carries it). `monitor.h` untouched.
5. **VERSION left at 1.2** by the Developer (G9b keys on a new OpenSpec proposal; the spec is under `docs/`). Accepted, as FINE-GRID shipped without a bump.
6. **Struct size and wire layout** differ from the neighbours (two `uint` words for the call bytes; a 672-byte stats struct): documented in the header comments and the shim changelog.

## Addendum (QA, 2026-11-28): macOS fix `e385f099`

CI on PR #310 was red on macOS only: test (a)'s recorded hashes, made on Windows, cover float fields and differ on arm64 (TESTING_STRATEGY section 11). The Developer's `e385f099` (test file only, 29 insertions) adds a second hash per case over the platform-independent part (text, tier, round, in order), recorded on the same base build `e314b793`, compared on every platform; the float hash stays for Windows and Linux. Reviewed the diff: nothing else changed, no `src/` or `native/` line. Verdict unchanged: APPROVED (Reviewed-commit for the fix: `e385f0991adf5e4dc2dd894d3de6fecc67a126b9`).

## Not covered

No replay yet (QA's one false-decode control follows, `spec-qso-ap.md` section 3). No browser or on-air run: the gain during a real QSO is shown only by the Developer's synthetic sweep.
