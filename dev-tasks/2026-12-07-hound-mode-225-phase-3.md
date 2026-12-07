# Developer task: FT8 Hound mode (#225, phase 3)

**From:** QA, 2026-12-07. **Authorised by:** the Captain ("proceed"). **Reviewed by:** the Architect, accepted with edits that are
in (`git show f623a960:qa/rr-study/2026-12-07-1542-architect-to-qa-ruling-hound-mode-review.md`).

## Branch and order

Same sprint and **same branch** as `dev-tasks/2026-12-07-rtty-ru-multiplier-343-and-flake-345.md`: `feat/rtty-multiplier-343`, from
`qa/sprint-343-345`. Do that task first, commit it, then this one. One combined PR; QA opens it. Commit locally; do not push.

## Read

`openspec/changes/ft8-hound-mode/`: `proposal.md`, `design.md` (D1 to D8), `specs/hound-mode/spec.md`, `tasks.md` section 1. The spec
is the contract.

## Traps (code locations at `1fc5fefb`)

- The answerer aborts when its partner works another station (`QsoAnswererService.cs:1278-1287`). A Fox does that constantly; the
  Hound must not.
- The answerer always follows `RR73` with a `73` (`QsoAnswererService.cs:1618-1632`). A Hound sends none.
- The answerer writes the partner's frequency into the saved transmit offset (`QsoAnswererService.cs:1057-1069`). The Hound must not.
- Contest forms are inert for every consumer (FR-150, `Ft8Decoder.cs:1518`). Only the Hound service, with the switch on, reads 0.1
  messages. Leave the predicate and the other consumers alone.
- Reports can arrive in a **late batch** (see the answerer's `HandleLate*` methods). Cover that path with a test.
- A compound Fox: our messages use its base call, the hash field and the ADIF record the full call (design D7).

## Rules

- No WSJT-X source. No native or shim change in this task.
- `Q`-prefix calls only; no radio maker or model name. No bare delays in tests (`TESTING_STRATEGY.md` section 11).
- **Never key a radio.** Do not start the station daemon, touch its config directory or open a serial or audio device.
- If a requirement cannot be built as written, stop and tell QA.

## Acceptance

Every spec scenario has a test, the existing answerer and caller tests pass unchanged, and the full unfiltered suite is green. No
replay and no on-air test.

## Hand-back

To the QA session: commit SHAs, test counts, anything done differently, and how an operator uses the new controls.
