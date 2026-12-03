# QA (k) review of the #327 spec (decodes before the slot ends) and its amendment 1

**Stamped:** 2026-12-03 19:50Z (`date -u` 19:50:19Z). **Spec:** `qa/rr-study/2026-12-03-1939-architect-to-qa-spec-327-decodes-before-slot-end.md` (Architect, `arch/decodes-before-slot-end-327`, `bca2bb6a` + amendment 1 `984c0314`). **Verdict: ACCEPTED with amendments C1 to C6**, carried into `openspec/changes/decodes-before-slot-end/design.md`. No (k) refusal: the one replay (§4) is descriptive; its identity check is mechanical; no pass/fail bar needs a number from data.

Everything below is from reading `main` `37897ef3`. Nothing was run or reproduced.

## FILE:LINE

Holds: `DecodePump.cs:107` (staged decode), `:129` (`PublishFirstAsync`); `ftz_decoder.c` process-wide call lock around the whole call; `Ft8Decoder.cs` round-0 hand-off and the 13 s less reserve budget; `ft8_hash_state_size/_save/_restore` still exported; `earlyDecode*` on the removed-keys list; the click paths, the wake-up batch and the phase check in both services; `MergeIntoSnapshot`, `ProcessLateBatchAsync`, the `BatchNumber > 1` dispatch. Last FR in use: FR-126, so the new numbers are **FR-127** (partial pass) and **FR-128** (queued click).

## Findings and amendments

| id | finding | resolution |
|---|---|---|
| **C1** (the one that matters) | R12's timer sends the reply at the slot start, so the service is blocked transmitting when batch 1 of the slot **before** the transmission (N) arrives. That batch is read afterwards and takes the ordinary cycle path (`ProcessBatchAsync`; there is no `CycleStart` guard for batch 1 in `HandleWaitReportAsync`). It consumes `_skipNextRetry`, which exists to skip our **own** TX slot (A-01, `QsoAnswererService.cs:1027`, `:1230`). Batch 1 of N+1, our own slot, is then counted as a missed reply and `RetryOrAbortAsync` retransmits **in the partner's slot**. The caller has the same structure (`QsoCallerService.cs:755`, `:911`, `:1044`). The spec's test 3 ("batch 1 sends nothing") would pass and miss it. Today the same path needs a right-phase click in the ≈ 0.36 s between the boundary and batch 1; the timer makes it the normal path | a batch 1 whose `CycleStart` is not later than the cycle of the last transition never enters the cycle paths: no retry, no skip-guard change, no CQ repeat, no counter. Tests run on through N+1 and show **no** retransmission (3.7, 3.8) |
| C2 | the wake-up batch's `CycleStart` is computed from the clock at posting time, from `DateTimeOffset.UtcNow` and not `_timeProvider` (`QsoAnswererService.cs:494`). A timer that fires a few ms early names the previous slot: the phase check or the 11.25 s rule rejects it, and the reply silently falls back to batch 1 | the timer's wake-up names the **target** slot; due time and phase come from `_timeProvider`; a timer that fires before the boundary re-arms (3.5) |
| C3 | the QSO, UDP and PSK Reporter channels are declared single-writer (`Program.cs`; `QsoBatchQueue`'s trimming writer). The partial pass is a second writer unless its publishing is serialised with the pump's | the partial pass publishes everything (panel, `ALL.TXT`, admission, channels, text record) **before** it releases the gate (2.3) |
| C4 | R4's check "the Developer verifies" has no mechanical backing for the lean path. `native/ftz_decoder/ftz_decoder.c` is `#include`d into `ft8_shim.c` (`:1699`); `HashStateCompletenessTests` parses the build lists and the vendored and patched trees, never that file, and its roots are the classic entries (`ft8_decode_all` …). So no test would notice an unsaved lean static | extend that test: scan the included lean source, add the lean entry points as roots, list every static it reaches. Reading the code I expect **no new image member** (the lean unpack writes the `g_h12_*` counters and the session table, all in the image; the lean statics are the call lock, the worker pool and the per-worker coherent contexts) (1.2) |
| C5 | R2 asks whether the budget bounds round 0's tier A. **It does not:** `ftz_tier_a_item` has no deadline test (`ftz_decoder.c:396-414`); tier B, CQ-AP and QSO-AP do (`:422`, `:461`, `:507`) | no native change for it. The 200 ms margin is not a guarantee; `gateWait_ms` (R9) and the replay's `wall_ms` show what it costs |
| C6 | R12(b): the answerer **can** hold a CQ target and a jump-in at once (`ArmPendingTarget` does not clear `_jumpPartner`; `EngageAtAsync` does not clear the pending target): **DP6 holds**. The caller's `EngageAtAsync` is a no-op (`QsoCallerService.cs:496-504`), so the caller has no jump-in. An armed Resend last (#314) is a third queued transmission the spec does not mention | arming a row click also cancels an armed Resend last; arming Resend last also clears a queued row reply (**QA's call**, same "latest wins" rule, open to the Captain's veto) |

## Limits to state, not amendments

- A `<...>` hashed row can render differently in the partial and the full pass when the full window decodes the announcing message; the two texts differ, so both rows show.
- From ≈ 13.3 s to ≈ 15.3 s the answerer's snapshot holds only the new cycle's partial rows, so an external reply on a row of the previous cycle is refused 2 s earlier than today.
- The UDP channel keeps capacity 2 with one more batch per cycle.
- The Settings page change meets #309 (`feat/mobile-309`, not pushed); whichever lands second rebases.

## Checked and accepted as written

R1, R3, R5, R6, R7, R8, R9, R10, R11; default on, 13.0 s, 200 ms, 100 ms, 12.0 to 14.5 s (decision values, stated as such); the automation not acting on partial rows (the reason holds: `AlignLateStart` times from the slot containing now); rows never updated or withdrawn; the new key names; the one replay.

**Predictions:** DP6 holds (above). DP1 to DP5 open.
