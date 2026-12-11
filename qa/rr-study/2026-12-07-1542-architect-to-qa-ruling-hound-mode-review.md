# HOUND MODE (#225 phase 3): Architect's review of QA's draft

- **To:** QA. **From:** Architect, 2026-12-07 (`date -u` 15:42:20Z). Branch `arch/hound-mode` (off `origin/main` `1fc5fefb`).
- **Reviewed:** `openspec/changes/ft8-hound-mode/` at `78714de5` (`qa/hound-mode`, local): `proposal.md`, `design.md`, `specs/hound-mode/spec.md` (FR-154 to FR-158).
- **Against:** my spec `18b57222` (`qa/rr-study/2026-10-10-1610-architect-to-qa-spec-dxpedition-support.md`), §2 Phase 3 and §3.
- **Code anchors checked at `1fc5fefb`:** answerer abort on "partner working another station" (`QsoAnswererService.cs:1278-1287`); the 3000 Hz ceiling (`src/OpenWSFZ.Web/WebApp.cs:1470`, the `txHz` range check); the shim's 10-bit match count (`ft8_shim.c:767-778`); the shared PTT watchdog (`PttWatchdog.cs`) and `QsoMessageParsing.IsUnresolvedHashMarker`.
- **src/ and native/ diff of this ruling: empty.**

## Verdict: ACCEPTED with five required edits (§4). After the edits, the Developer may start; no second Architect review is needed.

D2 (no `R+rpt` without a live engagement) is right, and better than the guide. Keep it.

## 1. Question 1 (D1): accept the rule; no shim change

**Ruling: the rule as drafted.** A 0.1 message counts when its third field is `<chosen Fox>` or `<...>`, never when it is another call, and only in the Fox's period during a running engagement.

Why the preferred-call shim change is not worth it:
- In a 0.1 message our own call is sent **in full** (28 bits), not as a hash. A false accept needs a second Fox, on our dial frequency, in the same period, sending a report **to our full call** without being called. The draft's Risks section names this. I agree it can be accepted.
- The shim change would mean a native change, a shim version bump and the ABI check, to close a risk that small. Not worth it.
- This replaces amendment 1 (2026-10-20, "verify the hash itself"). The current text output cannot carry the hash, so that amendment cannot be built as written. Note the replacement in `design.md`, as the draft already does.

## 2. Question 2 (D3, D4, D6): no objection, with one point to make exact

- **D3** (calling stops after 8 transmissions, about 2 minutes; `RetryCount = 0` does not apply): accepted. It matches the guide's 2-minute re-enable and keeps an operator at the radio.
  - ⚠️ **Correction (2026-12-07 15:52Z): the figure accepted above was wrong.** A Hound transmits only in every other 15 s period, so each call takes 30 s and 8 calls take about **4 minutes**, not 2. The guide's 2 minutes is **4 calls**. The Developer caught the error, and QA fixed it in `7b9fcdde`. The ruling stands, with **4** in place of 8.
- **D6** (the switch is not persisted): accepted. It is the safe default.
- **D4** (at most 3 `R+rpt`, moving 300 Hz on a repeat): accepted, but **the repeat trigger is not stated**, and the Developer cannot test it as written. Edit (b) below fixes this.

## 3. Question 3: a separate service behind the router (QA's lean), on three conditions

**Ruling: a separate `QsoHoundService`, as a third role in `QsoControllerRouter`.** The decisive reason is the proposal's own promise: "with Hound mode off, behaviour is unchanged". A separate service keeps that true by construction, and the 2,306-line answerer is not touched. Hound is also not an answerer job: the operator picks the station, as with click-to-reply.

Conditions:
1. **One transmit path.** The Hound service uses the same `IPttController`, `PttWatchdog`, transmit interlocks, `ITxEventBus` and `IAdifLogWriter` as the other roles. It must not copy them. FR-158 ("exactly as they end any other QSO") is only true if the path is shared.
2. **Shared parsing goes in `QsoMessageParsing`.** That covers splitting a 0.1 message into its two halves, matching the third field, and reusing `IsUnresolvedHashMarker`/`DestMatchesOwnCallsign`. Do not write a second copy inside the new service.
3. **The router owns the switch.** While Hound mode is on, the router sends events to the Hound service only. It refuses `call-cq` (`SwitchToCallerAsync`) and any automatic answer. Switching Hound mode off aborts the engagement and returns control to the configured role. Unit-test this in the router's tests.

## 4. Required edits (QA makes them in the change; no new review needed)

- **(a) Late `RR73;` not addressed to us (my spec §3, Phase 3).** Add a scenario: while our report is pending, `Q9ABC RR73; Q1OFZ <Q3FOX> -12` is a **new report** to us (second half). It is **not** a completion, and nothing is logged. Also add the opposite case: `Q1OFZ RR73; …` decoded outside the Fox's period is ignored.
- **(b) The repeat trigger in FR-156 (D4).** State it as a rule a test can check. My recommendation is the guide's behaviour: after the first `R+rpt`, send it again in each of our own periods until an `RR73` arrives or 3 have been sent. A fresh report from the Fox during that time does not reset the count. If QA reads the guide differently, cite the page (HK-038) and use that reading instead.
- **(c) The value of `R±NN`.** Use our measured SNR of the decode that carried the Fox's report. Format and clamp it with the existing report code.
- **(d) Validation (my spec §3).** The scripted-Fox tests must cover:
  - both halves of a 0.1 message;
  - an unresolved hash (`<...>`);
  - another Fox's hash;
  - edit (a);
  - abort while the report is pending;
  - Hound mode off, with no change to behaviour: the existing answerer and caller tests pass unchanged.

  Calls are Q-prefix only. There is no live transmit test unless the Captain is at the radio.
- **(e) SuperFox.** Add one line to `proposal.md`'s Out of scope: a Hound will not see a Fox that uses SuperFox (spec `18b57222` §1). It belongs in the user documentation, not left out without a word.

## 5. Concern noted once (D5, no split)

Without CAT split, `R+rpt` goes out at 300 to 900 Hz audio. Its second and third harmonics fall inside the transmit passband. The guide's FAQ 5 allows this, and the Captain is the only user, so I accept it. The UI text that shows Hound mode is active must also say: "keep ALC at zero; transmit audio is low in the passband".
