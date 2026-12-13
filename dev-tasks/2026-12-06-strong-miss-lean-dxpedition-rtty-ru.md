# Developer task: decode DXpedition (0.1) and ARRL RTTY Roundup (3) messages (#225)

**From:** QA, 2026-12-06. **Authorised by:** the Captain ("go with your recommendations, A+B and C alongside").

## Branch

`feat/strong-miss-lean-a`, from `qa/sprint-strong-miss-lean` (local; `main` `370129c8` plus the Architect's spec, this OpenSpec
change and this file). Commit locally. Do not push. One combined PR; QA opens it.

## Read, in this order

1. `qa/rr-study/2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`: §0 (causes, file and line), §1 (A1 to A5,
   tests), **§10 (QA's findings: 10-bit hash suppression is IN SCOPE; T3 redefined)**. Parts B and C are not yours.
2. `openspec/changes/decode-dxpedition-rtty-ru/`: `proposal.md`, `design.md`, `specs/`, and `tasks.md` (section 1 and 2 are your checklist).

## Rules

- **Clean-room.** Field layout from `native/ft8_lib_vendor/ft8/message.h` (MIT) and the published protocol description only. Read no
  WSJT-X source. Say so in the commit message.
- Display only: no auto-answer, QSO step, Hound mode or ADIF. A 0.1 text naming `MyCall` is displayed and highlighted, nothing else.
- Out of scope: 0.2, 0.3/0.4, 5, 0.6; transmitting; AP changes.
- 10-bit hash: apply the 12-bit multiplicity rule (`ft8_shim.c:876-893`); leave `tls_h12_*` / SUP-B untouched.
- **Do NOT run ASan/UBSan/fuzz locally** (Captain, 2026-11-27). No bare delays in tests (`check_test_delay_sync.py`).
- `Q`-prefix calls only in tests and fixtures; no radio maker or model name.
- **The station daemon is running.** Do not touch it, its config directory or any serial/audio device.
- Bump the shim version and `VERSION`; commit before G9b reads them.
- If a requirement cannot be met as written (for example T6 needs a 0.1 synthesiser the tooling lacks), stop and tell QA.

## Acceptance

T1, T2, T2b, T3a, T4, T5, T6 green, the full unfiltered suite green. `Ft8Decoder` plausibility changes covered by T4.

## Hand-back

To the QA session: commit SHAs, test counts, how T6 was done, the shim version chosen, and anything done differently. QA then does the
HK-039 review, `pre_merge_check`, T3 on the night's `;` rows, and the check replay.
