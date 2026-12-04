## 1. Tests first: the decode side (Developer; unit tests; fake clock; `Q`-prefix calls only; no sleeps or fixed delays, TESTING_STRATEGY §11; test names `FR-131: ...` / `FR-132: ...`)

- [x] 1.1 Framer: the cut window holds exactly the trigger count of real samples and zeros after; one per window; nothing with the setting off.
- [x] 1.2 (C4) `HashStateCompletenessTests` scans the included lean source with the lean roots; a planted unlisted static makes it fail.
- [x] 1.3 **Full window unchanged:** on fixture audio the staged batches (texts, SNR, DT, frequency, order, batch numbers) and the cross-cycle store are identical with and without a partial pass first. Positive control: with the restore disabled the check can fail (pick a fixture with a hashed call), or say that none does.
- [x] 1.4 Pump filter: an early text is not repeated on panel, `ALL.TXT`, UDP, PSK Reporter; QSO channels get the full batch 1; the archive count is the full count.
- [x] 1.5 Gate: busy at the cut gives `skipped-busy`, nothing published, the pump never blocked by a skip. Dial change gives `skipped-dial`. A throwing pass leaves the next cycle running.
- [x] 1.6 (C3) All publishing of the partial pass happens before the gate is released.
- [x] 1.7 QSO services: a partial batch while Idle updates the snapshot and nothing else (state, TX calls, counters, pending target); in a Wait state with the partner's report it causes no transition; batch 1 then behaves as today.
- [x] 1.8 Settings: defaults, clamp, POST overlay, stored `earlyDecodeEnabled: true` switches nothing on.

## 2. Implementation: the decode side

- [x] 2.1 Framer second output (R1); `Ft8Decoder` partial entry (R3) with the state save/restore (R4).
- [x] 2.2 Decode gate: the pump around the whole staged decode, the partial pass with `Wait(0)` (R2), dial rule (R7), fault rule (R10).
- [x] 2.3 Publishing and the per-cycle text record (R5, C3); `DecodeBatch.PartialBatch = 0`; channel capacity 7 batches per cycle (R6).
- [x] 2.4 The `partial:` line (R9); settings, config example, Settings page controls (R8).

## 3. Tests first: the queued click

- [x] 3.1 Click at 13.5 s into the partner's slot: exactly one whole clip at the next slot start with no decode batch arriving.
- [x] 3.2 A second click before that start replaces the first (one TX, the second row), across kinds (CQ row, then a non-CQ row).
- [x] 3.3 (C6) A row click cancels an armed Resend last, and Resend last clears a queued row reply.
- [x] 3.4 Abort before the window: nothing sent, timer cancelled.
- [x] 3.5 (C2) A timer that fires 20 ms early still sends at the target slot, once.
- [x] 3.6 Caller: a responder known only from a partial batch gets the report with that row's SNR.
- [x] 3.7 (C1) Answerer: after the queued reply, deliver batch 1 of N, then batch 1 of N+1 (both without the partner): **no** retransmission, retry count unchanged; the next partner-slot silence then counts as today.
- [x] 3.8 (C1) The same for the caller, including no CQ repeat.
- [x] 3.9 Existing answerer, caller, router, engage-decode, resend-last and web suites unchanged and green. **Stop and tell QA if one of them needs a change.**

## 4. Implementation: the queued click

- [x] 4.1 Both services: the timer, the one-queue rule, the pre-transition batch rule (R12, C1, C2, C6).
- [x] 4.2 Caller: record responders from the partial batch (R12(d)). Panel: shows the latest armed row, no new control (R12(e)).

## 5. Docs

- [x] 5.1 `REQUIREMENTS.md` FR-131 and FR-132, a note on FR-083 pointing to FR-131, FR-091's batch list, changelog row; README setting table; `config.example.json`; `VERSION` (next free minor; #309 holds 1.7 if it merges first). No native change unless 1.2 shows a gap.

## 6. Verification

- [x] 6.1 Full unfiltered `dotnet test OpenWSFZ.slnx`; `node --test web/js/*.test.js`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck. Do NOT run ASan/UBSan/fuzz locally.
- [x] 6.2 QA: HK-039 review of each Developer commit.
- [x] 6.3 QA: the one replay (spec §4): share, `partialOnly`, `wall_ms`, identity with the pass on and off, cut points 12/13/14 s if under 2 h.
- [x] 6.4 QA: `pre_merge_check` from a clean checkout; push on the Captain's go.
