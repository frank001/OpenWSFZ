# Developer task: #252 step 2, the Radio control window (Transmit and Receiver tabs) through `rigctld`

**Date:** 2026-11-30
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-11-30-1802-architect-to-qa-spec-252-step2-radio-control-window.md`) and QA's (k) review (`qa/rr-study/2026-11-30-1810-qa-k-review-252-step2.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-30 ("spec step 2"; Transmit and Receiver tabs chosen in the Architect's window; his #252 comment of 2026-10-25 for the window).
**Branch:** `feat/radio-control-252-step2` (QA's branch, off `main` `55bead5c`; it carries the Architect's spec, the OpenSpec change `radio-control-window` and this task). Work on your own branch from it and hand back the commit(s).
**HK-011:** `src/` and `web/` change, a separate Developer session. **Do not push, open a PR or merge**; QA pushes, once per sprint. **Do NOT run ASan/UBSan/fuzz locally** (there is no `native/` part).
**Test requirement (the Captain's rule, 2026-11-24):** unit tests and QA's review; no replay. The walkthrough V1 to V4 is QA's, on the Captain's go.
**Calls in tests are `Q`-prefix only (NFR-021).**
🔴 **NFR-019: no transceiver maker or model name anywhere** (code, identifiers, comments, tests, test data, UI text, docs, commit message). Hamlib, `STRENGTH`, `PREAMP`, `RFPOWER_METER` and the other tokens are fine. Merge-blocking.
🔴 **Test names: `FR-nnn: Tx ...` with the colon right after the ID** (Gate G3 read nothing else last time). FR numbers: FR-119 capabilities and allow-list, FR-120 lease and polling, FR-121 API, FR-122 the window.

---

## 0. Read first, in this order

1. `openspec/changes/radio-control-window/proposal.md`, `design.md` (the P0 facts of Hamlib 4.7.2 and QA's amendments **B1 to B3 bind you**), `specs/rig-control-window/spec.md`, `tasks.md` (tests 1.1 to 1.12, implementation 2.1 to 2.6).
2. The Architect's spec, §2 (S1 to S7) and §3 (T-S1 to T-S10). Where `design.md` and the spec differ, **`design.md` wins**.
3. Step 1's code you build on, which is on `main`: `RigControl.cs`, `RigctldConnection.RigControl.cs`, `CatPollingService.RigControl.cs`, `RigEndpoints.cs`, `RigState.cs`, and the Settings dialog in `web/js/main.js` and `web/index.html`.

## 1. What to build, and what costs most if missed

- **The lease, and "no lease = step 1".** `GET /api/v1/rig/controls` renews a 5 s lease on a monotonic clock (a seam for the fake clock) and sends no CAT command. With no lease the poll sends exactly step 1's commands in step 1's order (T-S3 compares with step 1's own list). This includes **QA amendment B1: the `power2mW` range conversion for `minWatts`/`maxWatts` runs only under a lease** (first poll of a lease, and when the mode or the dial's band changes), never in a lease-less poll.
- **Whole-token parsing for every name** (`RF(` is not `RFPOWER(` is not `RFPOWER_METER(`); the dB lists come from the `Preamp:` and `Attenuator:` lines, the ranges from the `NAME(min..max/step)` tokens, never from each other (the dummy's lists disagree with each other on purpose). A malformed line makes that control unsupported with one Warning and never fails the connect.
- **`rigctld` validates nothing** (P0: `PREAMP 15`, `AF 1.5`, `NB 7`, `MICGAIN` all answered `RPRT 0`). You validate every set before sending: preamp and attenuator = 0 or a listed dB step; AF and RF within the set-level range; NB and NR a JSON boolean; a name outside the allow-list is `422 not-allowed` and sends nothing. `STRENGTH` is never range-checked (real values go below the nominal range).
- **The allow-list is one table**; capability filter, poll plan, `/rig/controls` and POST validation all derive from it. Nothing outside it is ever sent.
- **Every extra read keeps step 1's rules** (`ReadExtraAsync`: own lock acquisition, 500 ms timeout, late-reply discard after a timeout, a failed read nulls only its own field and never enters the connection-failure path). T-S5 proves a PTT request waits for at most one command with meter reads running. Gate the meter reads by `IPttKeyState`, not by a CAT command.
- **Receiver sets are allowed while keyed**; D1 (mode refused while keyed), the cap and the interlock are untouched.
- **B2: every set is logged with source `api`** (the window uses the same endpoints; the daemon cannot tell), UTC `Z`, the control name, the requested value, the read-back, the outcome. The extra poll reads log nothing.
- **The window:** `web/radio.html` + `web/js/radio.js` copy the Settings dialog pattern (modal `<dialog>`, fresh iframe, four close paths, the API key on the link, `refreshConfigDerivedState()` on close, `role="tab"` tabs). **Reuse the Settings code path; do not fork its logic.** The button is enabled only with `cat.enabled` and `cat.rigModel === "RigCtld"` (tooltip with the reason otherwise). The window never shows a value it sent unless the radio read it back; a failed set shows its reason and the control returns to the last read value. The S-unit conversion is one pure function with a test. The slider stays disabled until `minWatts`/`maxWatts` are known (B1: the first `GET` returns them null).
- `VERSION` bump as G9b requires; `REQUIREMENTS.md` FR-119 to FR-122 and a changelog row; the operator guide section (brand-neutral); commit before running G9a/G9b.

## 2. Tests

`tasks.md` 1.1 to 1.12. Fake `rigctld` = step 1's scripted TCP server (extend it, do not copy it). No sleeps, no fixed delays: park a delay on a gate or poll on a positive condition (`OpenWSFZ.TestSupport.Poll.*`, TESTING_STRATEGY §11); the lease uses a fake clock. Run each test project separately and quote each "Passed: N" with the exact command lines, plus `node --test web/js/*.test.js`, `TraceabilityCheck` over all test assemblies with the debt file, and `check_test_delay_sync.py`.

## 3. Out of scope

The Tuner tab and VFO/split/band; mic gain, compressor, VOX, monitor and every other control outside the allow-list; sharing the radio through `rigctld`; meter calibration; a non-modal panel; `native/`; **do not edit `qa/` or `openspec/changes/radio-control-window/` except ticking `tasks.md` boxes**.

## 4. Report back

The commit SHA(s); per-project "Passed: N" with the exact commands; the TraceabilityCheck result; the VERSION proposal and the G9a/G9b result; anything in `design.md` you could not follow, with the reason. Stop and tell QA if a test outside your new ones changes.
