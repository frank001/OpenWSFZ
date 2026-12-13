# Architect to QA: issue #327. Decodes before the slot ends

**Stamped:** 2026-12-03 19:39Z (`date -u` 19:39:04Z, when drafting began). **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does the HK-039
review and the push. Branch `arch/decodes-before-slot-end-327`, off `origin/main` `37897ef3` (v1.6; local, docs only).

**The Captain, first-hand in the Architect's window, 2026-12-03:**
- *"spec gh issue #327"*.
- *"I think we shouldn't label it early decodes anymore. they are just decodes, do you agree?"* The Architect agreed and
  set out what that means (rows go everywhere batch 1 goes, the full-window decode is unchanged, the extra pass gives way,
  a row the full window would not have found stands, a new era). The Captain: *"yes, write the spec"*.

🔴 **No new kind of row.** The rows found before the slot ends are **ordinary decodes**: no mark, no "confirmed" or
"unconfirmed" state, no separate WebSocket message, no matching step. This replaces FR-083's design, not restores it.
🔴 **The full-window decode is unchanged by construction** (§2 R3, R4): same input, same native state, same output, same
cross-cycle store. Rows already published are filtered **after** the decoder, in the pump, never inside it.
🔴 **The QSO automation does not act on these rows** (§2 R6). It acts on the full-window batches exactly as today. This
is a change from what I told the Captain before I read the transmit path (§0, "the trap"); it is listed in §7 for his veto.
🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests and QA's review, plus **one** replay (§4), numbers reported,
he decides. **No local ASan/UBSan/fuzz runs** by the Developer.

## 0. Evidence this rests on (`origin/main` `37897ef3`)

- **The issue's measurement** (one observation, 2026-12-03, Linux, synthetic audio, one signal per slot, 10 slots): first
  `ALL.TXT` line at median **15.36 s** after slot start for OpenWSFZ, **12.00 s** for WSJT-X. Decode median 289 ms over 72
  cycles. So the gap is **when decoding starts**. WSJT-X's 12.00 s line is in `ALL.TXT` itself: it writes its
  before-the-end rows as ordinary decodes, which is what the Captain asked for.
- **Today's decode starts at the window close.** The pump reads a completed 180,000-sample window and calls the staged
  decode (`src/OpenWSFZ.Daemon/DecodePump.cs:107`). Round 0 is batch 1, handed off by the native call
  (`src/OpenWSFZ.Ft8/Ft8Decoder.cs:730`) and published to every sink by `PublishFirstAsync` (`DecodePump.cs:129`).
- **One native decode at a time.** `ftz_decode_cycle` takes a process-wide lock for the whole call
  (`native/ftz_decoder/ftz_decoder.c:1830`). The previous cycle's later rounds and cross-cycle round can run for up to the
  13 s cycle budget (`Ft8Decoder.cs:69`), i.e. into the next slot. On a busy band they can still hold the lock at the cut.
- **Process-global callsign state.** The lean engine unpacks against the shim's callsign table (it is `#include`d into
  `ft8_shim.c` to share it; `ftz_decoder.c:9-11`). A second decode of the same audio writes to it. FR-083 met this with
  three exports that save and restore the process-global decode state (`ft8_hash_state_size/_save/_restore`, shim
  20260058, bound at `src/OpenWSFZ.Ft8/Interop/Ft8LibInterop.cs:798-808`, `:1725-1750`). **They are still exported.**
  Whether they cover everything the lean round 0 writes (the 12-bit-hash counters behind `GetH12*Count`, added later)
  is **not verified** (R4).
- **The removed FR-083 code is in git** at `30444ee0^`: the framer cut (`CycleFramer.cs`, `EarlyTriggerSamples` and the
  zero-filled copy), the service with its `Wait(0)` gate and dial-frequency rule (`EarlyDecodeService.cs`), the
  coordinator. Reuse its **mechanics** (cut, gate, skip, dial rule, hash save/restore). Do **not** restore its matcher,
  marks, `decode-early` message or panel-only delivery.
- **The old setting names are reserved.** `earlyDecodeEnabled` and `earlyDecodeCutSeconds` are on the removed-keys list
  that start-up ignores (`src/OpenWSFZ.Config/JsonConfigStore.cs:158`). The new keys must have **new names** so a stale
  stored value can never switch anything on.
- **The trap (why R6).** A QSO service transmits **at once** when it decides (`QsoAnswererService.cs:1830`,
  `Ft8TimeHelper.ApplyLateStart`), timed from the slot that **contains now** (`Ft8TimeHelper.cs:114`). A decision taken at
  ~13.3 s into the partner's slot is 13.3 s ≥ 11.25 s, so it logs "not keying" and **sends nothing**, after the state
  has already moved. Supplementary batches are handled as "heard" by `ProcessLateBatchAsync`
  (`QsoAnswererService.cs:1332`, `QsoCallerService.cs:1077`), entered on `BatchNumber > 1` (`:660`, `:672`); their
  "can start whole" rule assumes the batch comes **after** the slot ends (`LateBatch.CanStartWhole`). Neither holds for
  rows found at 13 s.
- **A click already does the right thing.** A click arms a pending target for the opposite phase and fires on the next
  batch 1 whose following slot has that phase (`ArmPendingTarget`, `QsoAnswererService.cs:472`; the phase check at `:823`). A click at 13.5 s on a row
  of cycle C fires when batch 1 of C arrives (~15.3 s), whole. So the contest gain (seeing and choosing early) needs **no
  TX change**.
- **External replies are validated against a snapshot** of the latest batch (`TryEngageExternal`,
  `QsoAnswererService.cs:390`; `MergeIntoSnapshot`, `:1318`). If the rows reach UDP (GridTracker) but not that snapshot,
  a double-click there on such a row is refused as "not present". Hence R6's snapshot update.
- **Prior on the cut.** #122 gate 4a (classic decoder, four corpora): at 13.0 s of audio the partial decode held about
  **98 %** of the full window's rows. **That is a classic-era figure**, a prior only for the lean decoder (Captain
  2026-11-27: classic-era results do not bind lean). §4 measures it for lean.

## 1. What it does

At **13.0 s** of captured audio (setting, §2 R8) the daemon runs **one extra lean round 0** on the audio so far, padded
with zeros to the full length, and publishes what it finds as ordinary decodes: decode panel, `ALL.TXT`, UDP, PSK
Reporter, decode-filter admission. At the slot end the ordinary decode runs exactly as today. Its rows go to the same
sinks **minus any text this cycle already published**, so nothing appears twice. The QSO services get the full-window
batches **in full**, as today.

Expected effect (one signal per slot, as measured in #327): first row at about 13.0 s + 0.3 s ≈ **13.3 s**, against
15.36 s today, so about **4 s** before the 17.36 s whole-reply limit instead of 2.0 s. Prediction, not a measurement (§8).

## 2. Requirements (for the Developer, via QA)

**R1. The cut (framer).** Restore the framer's second output from `30444ee0^` `CycleFramer.cs`: once per window, the
first time the window holds `180,000 − round(12,000 × (15.0 − partialPassAtSeconds))` samples, write a **new**
`float[180,000]` holding exactly those samples and zeros after them, with the window's `CycleStart` and dial-frequency
snapshot. The full window is untouched. Setting off, or no second output wired: nothing is emitted (today's framer).

**R2. Gives way, never waits.** A shared decode gate (a `SemaphoreSlim(1)`) is taken by the pump around the **whole**
staged decode of a window (`DecodePump.cs:107`, all batches, including the cross-cycle round) and by the partial pass
with `Wait(0)`. Busy at the cut ⇒ the pass is **skipped** for that cycle (counted, logged, never queued). The pump waits
for the gate normally. The partial pass passes a native budget that ends **200 ms before the window closes**
(`budgetMs = time to window end − 200`), and skips if that is below 100 ms. **The Developer states whether the lean
budget bounds round 0's tier A** (it is documented for tier B, CQ-AP and the rounds, `Ft8Decoder.cs:714`); if it
does not, say so in the handoff report: the replay's gate-wait figure (§4) then shows what it costs.

**R3. Round 0 only, nothing persistent touched (managed).** A new entry on `Ft8Decoder` (for example
`DecodePartialAsync`) that runs the lean call with **rounds off, no residual, no cross-cycle stage, no XC round**, the
cycle's effort, CQ-AP and QSO-AP settings read once, and maps results with the same rules as batch 1 (plausibility,
region, worked-before, provenance tags; `Ft8Decoder.cs` `MapLean`). It **never** calls `_crossCycleStore.BeginCycle` or
`Record`, writes no instance field, and writes **no** per-cycle `lean:` log line (log parsers read those as cycles).
**Input level:** normalise to the target RMS using the RMS of the **captured samples only**, then zero-fill, so the real
audio enters at the level the full window gives it (normalising the zero-padded buffer would raise it by about
√(15/13) ≈ 1.07; input scaling is a closed arm, do not open it by accident).

**R4. Native state restored.** Around the partial pass's native call, inside the gate: save the process-global decode
state, run, restore in a `finally`. **The Developer verifies that `ft8_hash_state_save` covers everything the lean round 0
writes** (callsign table, the 12-bit-hash counters, any other static the call writes; the worker pool is not decode
state). If anything is missing, extend the export, bump `FT8_SHIM_VERSION`, rebuild `libft8.dll` and `libft8.so` (macOS
by CI). If nothing is missing, there is **no native change** and the report says so with the list checked.

**R5. Publishing (pump side, not decoder side).** A small per-cycle record, keyed by `CycleStart`, holds the message texts
the partial pass published (all mapped rows, before noise suppression), written **before** the gate is released.
- The partial rows go through the **same** visibility filter as batch 1, then to the panel (the existing `decode`
  message), `ALL.TXT` (unfiltered, as batch 1), the external-reporting channel, the PSK Reporter channel and filter
  admission. **Not** the cycle-audio archive (it stays once per cycle, at batch 1, with the full window).
- `PublishFirstAsync` and `PublishSecondAsync` drop rows whose text is in that cycle's record **for the panel, `ALL.TXT`,
  UDP, PSK Reporter and filter admission only**. The QSO answerer and caller channels get the full-window batches
  **unfiltered by this rule**. The archive's decode count stays the full-window `results.Count` (`DecodePump.cs:149`).
- The record of a cycle is dropped when that cycle's last batch is done.
- A row keeps the values it was published with (SNR, DT, frequency from the partial audio). No row is updated, replaced
  or withdrawn. A partial row the full window does not find stands.

**R6. QSO services: heard for clicks, not acted on.** The partial rows reach both QSO services as a `DecodeBatch` with a
new reserved number (`DecodeBatch.PartialBatch = 0`, documented on `DecodeBatch.cs`). Both services' dispatch
(`QsoAnswererService.cs:660`, `QsoCallerService.cs:672`) handles it **first**: while Idle, `MergeIntoSnapshot` (so an
external reply on such a row validates); then return. It never reaches the cycle path or `ProcessLateBatchAsync`: no
transition, no TX, no retry, no repeat count, no pending-target or jump-in firing, no `late batch` log token. One debug
line. The channel capacity (`LateBatch.BatchesPerCycleFallbackOn`, 6) goes up by one batch per cycle (to 7; capacity
7 × 2 + 2 = 16).

**R7. Dial frequency.** As FR-083 R10: a cut whose dial snapshot differs from the live frequency is skipped
(`dialFrequencyChanged`). If the full window is later discarded for a dial change after the cut, the partial rows stand:
they came from audio wholly at the old frequency, and are labelled with it.

**R8. Settings.** `decoder.partialPassEnabled` (bool, default **true**) and `decoder.partialPassAtSeconds` (seconds of audio,
default **13.0**, clamped to 12.0-14.5). Read once per window at the framer's dial-snapshot points, as before. On the
Settings page, in the decoder section: a checkbox *"Show decodes before the slot ends"* and a number field *"after …
seconds of audio"*. Names may change in the OpenSpec change; they must not be `earlyDecode*`. Config tests: defaults,
clamp, POST overlay, and that a stored `earlyDecodeEnabled: true` still switches nothing on.

**R9. One log line per cycle** (counts and milliseconds only, HK-037), written when the cycle's last batch is done:
`partial: cut_s=13.0 outcome=ran|skipped-busy|skipped-budget|skipped-dial|skipped-off|error rows=N wall_ms=… cpu_ms=…
fullRows=M alreadyShown=K partialOnly=P gateWait_ms=W`, where `fullRows` counts the full-window rows (all batches, before
the R5 filter), `alreadyShown` how many of them the partial pass had published, `partialOnly` the partial rows no
full-window batch found, `gateWait_ms` how long the pump waited for the gate. This line is how §4 and any later live look
are read; no other instrument is needed.

**R10. Faults.** A partial-pass exception is logged and skips that cycle's pass; it never stops the pump, the framer or
the next cycle (same rule as `DecodePump.cs` D3).

**R11. Docs.** `REQUIREMENTS.md`: a new FR (next free, FR-127), and FR-083's retirement note points to it. `README`
setting table, `config.example.json`, `VERSION` 1.6 → 1.7 (or the next free minor if #309 has taken 1.7 by then).

## 3. Tests (unit, the Developer's)

1. **Framer:** the cut window holds exactly the trigger count of real samples and zeros after; one per window; nothing
   with the setting off (port the removed framer tests from `30444ee0^`).
2. **Full window unchanged (the key test):** on recorded fixture audio, the full-window staged decode's batches (texts,
   SNR, DT, frequency, order, batch numbers) and the cross-cycle store are **identical** with and without a partial pass
   on the same window before it. Plus a **positive control**: with the restore disabled in the test, show the check can
   fail, or state that the fixture does not exercise the hash table and pick one that does (a hashed call).
3. **Pump filter:** a text published early is not repeated on the panel, `ALL.TXT`, UDP, PSK Reporter; the QSO channels
   get the full batch 1 unchanged; the archive count is the full count.
4. **Gate:** busy at the cut ⇒ `skipped-busy`, nothing published, the pump never blocked by a skip.
5. **QSO services:** a partial batch while Idle updates the snapshot and changes nothing else (state, TX calls, counters,
   pending target); in WaitReport containing the partner's report it causes **no** transition; batch 1 then behaves
   exactly as today.
6. **Settings:** R8's tests.

## 4. QA steps

1. **(k) review** of the OpenSpec change against this spec; HK-039 review of each Developer commit.
2. **One replay** (the minimal-test rule's one): choose a **busy** recording after listing every `artefacts\` folder with
   WAVs (standing rule). Per cycle, run the partial pass at 13.0 s and then the full-window decode in the same process,
   both through the daemon's code path or a harness that calls the same entries. Report (point figures, no intervals):
   - **share** = `alreadyShown / fullRows` (pooled and per density bin);
   - `partialOnly` per 100 full-window rows;
   - partial-pass `wall_ms` median / P90 / max on that machine (name the CPU);
   - **identity:** the full-window output equals a run with the pass off, cycle for cycle (the replay form of test 2);
   - **cut points, same run, descriptive:** share at 12.0, 13.0 and 14.0 s (it answers the one open choice, the cut);
     if that would take the run over 2 hours, 13.0 s alone.
   Results to `D:\Projects\claude\OpenWSFZ\qa\rr-study\results\` (standing rule), aggregates only (HK-037).
3. **What the replay cannot show** (say so in the report): skips caused by the previous cycle still running are a
   real-time effect, so they show up in the live `partial:` lines (R9) on his station, not in the replay. No extra live
   run is specified.
4. `pre_merge_check` once, before push (HK-006). Push on his go.

## 5. Eras and measurements

- **A new era** starts at the first daemon start on a build with the pass on: `ALL.TXT` rows then come partly from
  13.0 s of audio, with SNR and DT measured on it. Never pool live figures across it.
- **R&R and endurance runs:** each battery config must state `partialPassEnabled` explicitly. QA decides per series
  (S1's SNR-bias figure is the one most likely to move). The pre-check reads the key (QA tooling).

## 6. Limits, stated in the report

- 13.0 s, 200 ms, 100 ms and 12.0-14.5 s are **decision values**, not measured; 13.0 s comes from the classic-era 98 %.
- A signal that starts late, or one too weak for 13 s of audio, still arrives with the full-window decode, as now.
- On a busy band the pass is skipped whenever the previous cycle is still decoding at the cut. How often is unknown
  until the live `partial:` lines exist.
- The QSO automation gains nothing here (R6): an automatic reply still waits for the full window's batch 1.

## 7. Decisions

- **The Captain's, 2026-12-03:** these are ordinary decodes, not a labelled kind; they reach every sink batch 1 reaches;
  write the spec.
- **The Architect's calls, open to his veto:**
  - **R6: the automation does not act on these rows.** The reason is the trap in §0: acting at 13 s would time the reply
    from the wrong slot and send nothing. Clicks and external replies work. **The alternative** (the automation acts on
    them and holds the reply until the next slot starts) helps only when batch 1 arrives after 17.36 s, i.e. a busy band.
    It changes TX timing in both QSO services. Its own spec if he wants it.
  - Default **on**, cut **13.0 s** (re-read after §4).
  - Duplicates are removed **in the pump**, not in the decoder, so the decoder's output stays as today.
  - Rows keep their first values; nothing is updated or withdrawn.
  - New setting names (`partialPass*`), never the reserved `earlyDecode*`.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| DP1 | §4 replay: share at 13.0 s ≥ 90 % pooled on the busy recording (prior: classic gate 4a, about 98 %, four corpora) | 0.75 | C |
| DP2 | §4 replay: full-window identity holds on every cycle on the first build | 0.70 | C |
| DP3 | R4: the existing hash-state export needs **no** extension for the lean round 0 (no shim bump) | 0.55 | H |
| DP4 | §4 replay: partial-pass median `wall_ms` below 1,000 ms on the replay machine | 0.80 | C |
| DP5 | Re-measured as in #327 (one signal per slot), first `ALL.TXT` line at a median ≤ 13.6 s after slot start | 0.75 | C |

## 9. Amendment 1: a click queues the reply for the next TX window (Captain, 2026-12-03)

**Stamped:** 2026-12-03 19:46Z (`date -u` 19:46:04Z). **The Captain, first-hand, after reading §7's R6 call:**
*"my expectation as an operator would be that when a 'early' row is clicked that the reply is queued for the next tx
window. when another row is clicked before the next tx window the queue is cleared and replaced with the new row."*

R6 stands for the **automation** (it still does not act on these rows by itself). This amendment is about **clicks**,
and it applies to **every** click, whichever pass found the row, so a click behaves the same way all the time.

**What the code does today (`origin/main` `37897ef3`):**
- A click arms a held reply and posts one wake-up at click time: answerer CQ click `ArmPendingTarget`
  (`QsoAnswererService.cs:472`, wake-up `:495`), answerer click on another row `EngageAtAsync` (`:279`, wake-up `:306`),
  caller responder click `SelectResponderCore` (`QsoCallerService.cs:381`, wake-up `:414`). If the click lands in
  the wrong phase, the reply fires on the **next decode batch** whose following slot has the right phase (`:823`).
  For a click at 13.5 s that is batch 1 of the same cycle, at about 15.3 s on a quiet band. On a busy band, later, and
  a reply starting after 17.36 s is cut (`Ft8TimeHelper.cs:114`). If that cycle's decode is discarded (dial change),
  the reply waits a whole extra pair of slots.
- A second click **overwrites** the held reply's fields (same lock, same fields), so "replace" already holds **within
  one kind**. Across kinds it is not established: the answerer keeps a CQ target (`_pendingTarget*`) and a jump-in
  (`_jump*`) in separate fields.
- The caller fills in the report's SNR and the partner's grid from `_recentResponderDecodes`
  (`QsoCallerService.cs:903`, `:1139`), which only full-window batches write. A responder seen only in the partial
  batch is not in it: the lookup misses and the reply goes out without the SNR/grid the row showed.

**R12. One queued reply per QSO service, sent at the start of the next TX window.**
- (a) **Timer, not decode batch.** When a click arms a reply whose phase is not the current slot's, the service also
  schedules a wake-up at the **start of the next slot of that phase** (a timer through the service's `TimeProvider`,
  posting the same wake-up batch it posts today). The reply then starts at about 0 s into the window, as a whole clip,
  whatever the decode timing. A click in the right phase fires at once, as today (#259 late-start rules unchanged).
- (b) **Latest click wins.** Arming any queued reply in a service clears every other queued reply in that service
  (answerer: CQ target and jump-in; caller: pending responder and jump-in), and cancels the previous timer. A click
  after the window has started is not changed by this amendment (today's rules apply).
- (c) **Nothing else fires it twice.** When the timer has fired the reply, the decode batch that arrives later clears
  nothing and sends nothing extra (the held fields are already empty). Abort clears the queue and cancels the timer.
- (d) **The partial batch feeds the lookups clicks need.** R6 is extended: while handling a partial batch the caller
  records responders into `_recentResponderDecodes`, as the full batches do (record only: no automatic selection,
  no transition). The answerer already gets the snapshot update (R6).
- (e) **Panel.** No new control. The row clicked is the queued one; if the page already shows what is armed, it shows
  the latest click.

**Tests (unit):** (1) a click at 13.5 s into the partner's slot sends exactly one whole clip at the next slot start
with no decode batch arriving; (2) a second click before that start replaces the first (one TX, the second row's call
and frequency), across kinds (CQ row, then a non-CQ row); (3) the batch 1 that arrives after the timer fired sends
nothing; (4) abort before the window: nothing sent, timer cancelled; (5) caller: a responder known only from a partial
batch gets the report with the SNR shown on that row.

**Effect on clicks of ordinary rows** (stated so it is not a surprise): a click at 15.5 s on a batch-1 row in the right
phase fires at once, as today. A click on a row during the partner's slot now fires at the slot start instead of when
batch 1 is processed, so about 0.3 s earlier on a quiet band, and whole on a busy one.

**Decision record:** queued-for-next-window and latest-click-wins are **the Captain's**, 2026-12-03. The timer as the
mechanism and (d) are the Architect's.

| # | prediction | P | class |
|---|---|---:|:---:|
| DP6 | R12(b): the answerer today can hold a CQ target and a jump-in at the same time (the Developer confirms or refutes from the code before changing it) | 0.60 | H |

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*

## 10. Ruling on QA's (k) review (C1 to C6)

**Stamped:** 2026-12-03 19:51Z (`date -u` 19:51:59Z). QA's review: `qa/rr-study/2026-12-03-1950-qa-k-review-327-decodes-before-slot-end.md`
(`qa/327-decodes-before-slot-end` `9f2e0bf5`), ACCEPTED with C1 to C6. **All six accepted as QA wrote them**; they bind
the OpenSpec change `decodes-before-slot-end` and the Developer task.

- **C1, accepted; checked in the code.** `_skipNextRetry` is set after our transmission to skip our own TX slot
  (`QsoAnswererService.cs:1027`) and consumed by the next cycle-path batch (`:1230`). With R12's timer the batch 1 of
  the partner's slot is read after our transmission and takes that guard; our own slot then counts as a miss. Rule:
  a batch 1 whose `CycleStart` is not later than the cycle of the last transition never enters the cycle paths, in both
  services. The tests run on through our own slot and show no retransmission. My test 3 would have missed it.
- **C2, accepted.** The timer's wake-up names the target slot; time and phase from `_timeProvider`; an early fire re-arms.
- **C3, accepted.** The partial pass publishes everything before releasing the gate (single-writer channels).
- **C4, accepted.** `HashStateCompletenessTests` scans the included lean source with the lean entry points as roots.
- **C5, accepted.** The budget does not bound tier A; no native change for it; the 200 ms margin is not a guarantee
  and `gateWait_ms` shows the cost.
- **C6, accepted, including QA's call** that an armed Resend last joins the one queue (a row click cancels it; arming it
  clears a queued row reply). It is the Captain's own "latest wins" rule applied to the third queued transmission;
  open to his veto. **DP6 HIT** (ledger).
- QA's four stated limits (hashed-row renderings, the snapshot window, UDP capacity 2, the #309 rebase) go into the
  report as limits, not changes.

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*

## 11. Ruling on the replay (§4)

**Stamped:** 2026-12-03 21:26Z (`date -u` 21:26:01Z). QA's report: `qa/rr-study/results/2026-12-03-decodes-327-replay/report.md`
(`qa/327-decodes-before-slot-end` `79ff1c09`; build `d3fe8979`, HK-039 APPROVED, `pre_merge_check` PASS).
**Accepted as reported; descriptive, no bar.**

- **Full-window decode unchanged:** 400/400 cycles identical at 12, 13 and 14 s, cross-cycle stage included. R3/R4 hold.
- **At 13 s:** 99.1 % of the full window's first-round rows, **64.3 % of all its rows**, are on screen before the slot
  ends. The other third (later rounds and the cross-cycle stage) arrive after the slot, as today: R3 made the pass
  round 0 only. Partial-only rows 0.10 per 100; pass wall median 158 ms, max 211 ms (7800X3D).
- **The cut stays 13.0 s.** 14 s adds 0.1 points and costs a second; 12 s loses 2.6 points (first round 94.9 %).
- **Predictions:** DP1 MISS (64.3 % against ≥ 90 %: I priced it against all rows when the design caps it at the
  first round's share), DP2, DP3, DP4 HIT, DP5 open (no live re-measure specified; it can be read later from the
  `partial:` lines and `ALL.TXT` times).
- **Not proposed now:** running later rounds in the partial pass to lift the 64 %. There is time on this machine
  (13.0 s + 0.16 s leaves about 1.6 s), but it needs tier A bounded (C5) and its own spec. The Captain's call after he
  has used it.

*Architect. Docs only; `git diff --stat -- src/ native/` is empty.*
