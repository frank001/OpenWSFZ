# Developer task: the TX-safety sprint (#261, #312, #213, #233, #189, and serial CAT PTT)

**From:** QA, 2026-12-05. **Authorised by:** the Captain, 2026-12-05 ("take that sprint including #312"; "all recommended").

## Branch

`feat/tx-safety-sprint`, from `qa/sprint-tx-safety` (local; `main` `b4cdb668` plus the spec, the OpenSpec change and
this file). Commit locally. Do not push. One combined PR; QA opens it.

## Read, in this order

1. `qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md`: §0.1 (what is wrong,
   with file and line), §1 (requirements A to F), §2 (tests T1 to T20).
2. `openspec/changes/tx-safety-sprint/`: `design.md` holds QA's additions **K1 to K3**; `tasks.md` is your checklist.

Suggested order: part 2 (serial CAT PTT), part 1, part 6, part 3, part 4, part 5. Separate commits per part help review.

## The three things that can hurt

- **Never the wrong unkey.** In the 11-digit command set, `TX0;` and `TX1;` **key** the transmitter. The command set
  comes only from that connection's own validated probe reply (B1, B8).
- **Never leave it keyed (K1).** After `TX1;` is written, every exit that is not a confirmation writes `TX0;`,
  cancellation and I/O exceptions included.
- **The switch is checked first** in `RigPttGuard.KeyDownAsync`, and a release is never refused.

## Rules

- No radio maker or model name in code, comments, tests or product text (NFR-019). `Q`-prefix calls only (NFR-021).
- **Do not open a real serial port, key the radio or start a daemon against the station config.** Fakes only; the
  antenna is disconnected.
- No `native/` change. Do NOT run ASan/UBSan/fuzz locally.
- If a requirement cannot be met as written, stop and tell QA; do not substitute your own.

## Acceptance

Unit tests T1 to T20 plus K1 to K3 green, the full unfiltered suite green, `openspec validate --all --strict`,
version check and TraceabilityCheck pass. Then QA's review. No replay.

## Hand-back

To the QA session: commit SHAs, test counts, and anything you did differently from the spec.
