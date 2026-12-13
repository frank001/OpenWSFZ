# Developer task: #252 radio control step 1, Hamlib `rigctld` launch, RF power and mode (read-only UI), cap, optional interlock

**Date:** 2026-11-30
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-11-13-2238-architect-to-qa-spec-252-radio-control-safety.md`) and QA's (k) review (`qa/rr-study/2026-11-30-1620-qa-k-review-252-radio-control.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-30 ("go with your recommendations ... normal way. you spec it for QA. QA writes the change for the developer using Openspec. The developer implements."; "proceed with #252 now").
**Branch:** `feat/radio-control-252` (QA's branch, off `main` `6611c0cd`; it carries the Architect's spec, the OpenSpec change and this task). Work on your own branch from it and hand back the commit(s).
**HK-011:** `src/` change, a separate Developer session. **Do not push, open a PR or merge**; QA pushes, once per sprint. **Do NOT run ASan/UBSan/fuzz locally** (this change has no `native/` part anyway).
**Test requirement (the Captain's rule, 2026-11-24):** unit tests and QA's review; no replay. The walkthrough W1 to W4 is QA's, on the Captain's go.
**Calls in tests are `Q`-prefix only (NFR-021).**
🔴 **NFR-019: no transceiver maker or model name anywhere** (code, identifiers, comments, tests, test data, UI text, docs, commit message). Hamlib, `RFPOWER`, `PKTUSB` and Hamlib model **numbers** are fine. A name that slips through is merge-blocking.

---

## 0. Read first, in this order

1. `openspec/changes/radio-control-rigctld/proposal.md`, `design.md` (the Hamlib facts of 4.7.2 and QA's amendments A1 to A5 **bind you**), `specs/rig-control/spec.md` (the requirements and scenarios), `tasks.md` (tests 1.1 to 1.19 and implementation 2.1 to 2.8).
2. The Architect's spec, §2 (R1 to R13) and §3 (T1 to T17). Where `design.md` and the Architect's spec differ, **`design.md` wins** (QA's amendments).
3. `docs/cat-control-operator-guide.md`.

## 1. What to build

Everything in `tasks.md` section 2. The points that cost most if missed:

- **`rigctld` does not validate.** Verified on 4.7.2: `\set_level RFPOWER 1.5` and `\set_mode BOGUS 0` both answer `RPRT 0`. You validate the range and the mode token yourself before sending; the read-back is the proof.
- **Match `RFPOWER(` as a whole token** in `\dump_caps`; `RF(` is RF gain and a prefix match would read the wrong level.
- **One lock acquisition per command**, never held across the poll (T7 is the test that proves it).
- **A failed extra read is a null field**, never the connection-failure path.
- **`RigPttGuard` is always installed** (pass-through with the interlock off, byte-for-byte today's behaviour) and tracks `IsKeyed` for D1.
- **Supervisor:** a launch change while keyed waits for the unkey (A4); the child never outlives the daemon (Windows: job object with kill-on-close; Linux: your choice, written into `design.md` as an addendum, and tested).
- **The interlock refusal reasons** are `rig-state-unknown`, `power-over-cap`, `power-unknown`, `mode-mismatch`, `transmitting` (for the mode set).
- **ADIF:** a pure function (typed, rig watts, state age) so T16 needs no wire.
- **NFR-019 scrub of the guide** lines 114-116, 125, 320 (A1) in the same commit as the guide edit.
- `VERSION` bump as G9b requires (user-facing); `REQUIREMENTS.md` FR-111 to FR-118 and a changelog row exactly as `tasks.md` 2.7 lists; commit before running G9a/G9b.

## 2. Tests

`tasks.md` 1.1 to 1.19. Fake `rigctld` = a scripted TCP server in the test project. No sleeps, no fixed delays: park a delay on a gate or poll on a positive condition (`OpenWSFZ.TestSupport.Poll.*`, TESTING_STRATEGY §11). T4 and T14 depend on the OS and on Hamlib; T14 skips with a stated reason when `rigctld` is absent (QA has 4.7.2 at `D:\Projects\claude\_qa-scratch\hamlib\x\hamlib-w64-4.7.2\bin` for its own run). Run each test project separately and quote each "Passed: N" with the exact command lines.

## 3. Out of scope

The control window and any new button; meters; rig profiles; Hamlib files in the repo or in a package; `SerialCat`; `native/`; the decoder; **do not edit `qa/` or `openspec/changes/radio-control-rigctld/` except ticking `tasks.md` boxes and the `design.md` Linux addendum**.

## 4. Report back

The commit SHA(s); per-project "Passed: N" with the exact commands; which of T4 and T14 ran and which skipped (reason); how the Linux child-lifetime is done; the VERSION proposal and the G9a/G9b result; anything in `design.md` you could not follow, with the reason. Stop and tell QA if a test outside your new ones changes.
