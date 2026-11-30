# Architect to QA: issues #313 and #314 together. A repeated report after RR73, duplicate log dialogs, a Resend control, and a decode list that holds still

**Stamped:** 2026-11-30 19:38Z (`date -u` 19:38:00Z, when drafting began). **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does the HK-039
review and the push. Branch `arch/qso-repeat-313-314`, off `origin/main` `ace3138a` (local, docs only).

**The Captain, first-hand in the Architect's window, 2026-11-30:**
- *"Let's proceed with gh issue #313"*, then *"let's include gh issue #314. this is related."*
- His three answers to the Architect's questions (each put with its data and options):
  - **D1 = Automatic** RR73 re-send to a just-completed partner who repeats his report;
  - **D2 = same call + band (+ mode) within 10 minutes** counts as the same QSO already logged;
  - **D3 = hold the decode list while the pointer is over it.**
- His addition to D3: *"that hold while point only applies during a qso"*.

🔴 **NFR-021:** examples and tests use `Q`-prefix calls only. The 2026-11-28 log lines quoted here are redacted
(`<CALL>`). 🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests plus QA's review are the acceptance. There is
no replay; the live check in §5 is reported, not a gate.

## 0. Evidence this rests on

### 0.1 What happened on 2026-11-28 (daemon log `openswfz-20261128T211440Z.log`, local time +01:00, read 2026-11-30, callsigns redacted)

- **22:27:30:** the **caller** sends RR73. The log dialog opens (the page's `GET /api/v1/prop-modes` follows the
  `qsoReview` event).
- **22:27:35:** he saves (`POST /api/v1/tx/log-qso`, `FR-051: ADIF QSO logged`).
- **22:27:43:** the caller's `QSO with <CALL> complete!`, then `aborted to Idle`, then
  `QsoControllerRouter: caller QSO ended — reverting active role to "Answerer"`.
- **The three repeats were his own double-clicks** on the partner's repeated R-report row, not automation. Each is a
  `POST /api/v1/tx/engage-decode`, followed by the answerer's `jump-in to "SendRr73"`:

  | engage-decode | late start (the log's own line) | clip skipped |
  |---|---|---|
  | 22:28:04.462 | 4473 ms into the slot | 3973 ms |
  | 22:28:36.525 | 6529 ms | 6029 ms |
  | 22:29:03.246 | 3250 ms | 2750 ms |

  Each ends with `complete!`, and a dialog opens each time (`prop-modes` again). He cancelled those dialogs, so the
  ADIF file has one record.
- **Why so late:** his own slot starts at :00/:30. The partner's repeat is decoded about 1.8 s into his next own slot
  (`Cycle …: N decode(s) found, elapsed≈1.7–2.1 s`). A human then has to see the row and double-click it.
  - An automatic reply keys at about the decode time, ~1.8 s late, like every normal reply.
- **What the late start does:** `TransmitAsync` keeps the signal time-aligned by **skipping the start of the clip**
  (`QsoAnswererService.cs:1683`).
  - Losing 2.75–6.0 s of a 12.64 s FT8 frame removes 22–48 % of its symbols. Whether his partner could still decode
    any of the three is **not known**; an unverified premise, priced in §8.
  - It is consistent with the partner repeating three times.

### 0.2 Code on `origin/main` `ace3138a`

- **The engage path:**
  - `POST /api/v1/tx/engage-decode` (`WebApp.cs:1577-1590`, the dispatch at `:1766-1793`) aborts and arms a jump-in:
    `OURS PARTNER R±NN/RRR` → `EngagePoint.SendRr73`; `RR73` → `Send73`.
  - The answerer fires it in `HandleIdleAsync` (`QsoAnswererService.cs:711-756`): no lateness rejection
    (D-CALLER-021, `:742-744`), only #259's last-start limit (`:727-738`).
- **The completion paths, each of which publishes a dialog or writes ADIF:**
  - `SendRr73` jump-in → `QsoComplete` → `BuildAndWriteQsoRecordAsync` (`QsoAnswererService.cs:1104-1131`);
  - `Send73` → `ExecuteTx73Async` → the same helper (`:1133-1136`, `:1545-1552`);
  - the helper publishes `qsoReview` when `tx.QsoConfirmation`, otherwise appends ADIF directly (`:1576-1612`);
  - the caller publishes `qsoReview` **before** its RR73 (`QsoCallerService.cs:1243-1253`), or appends ADIF after
    completion (`:1262-1267`).
  - **None of them knows the partner was just completed.**
- **The save:** `POST /api/v1/tx/log-qso` (`WebApp.cs:1911`) builds the record from the request (`:1913-1930`) and
  appends it (`:1973`). There is **no duplicate check**.
  - `AdifLogWriter.AppendQsoAsync` (`AdifLogWriter.cs:63`) derives the band (`DeriveBand`, `:180`) and registers it in
    a worked-before index (`:93`). That index is a set, not a time-stamped history.
- **"TX enabled"** is `tx.AutoAnswer` (`POST /api/v1/tx/enable`, `WebApp.cs:1409-1412`); `#tx-enable-btn` shows it
  (`web/js/main.js:79`, `:104`).
- **The decode list:**
  - new rows are **prepended** (`main.js:983`) and capped at `MAX_DECODE_ROWS = 200` from the bottom (`:28`,
    `:986-989`), so every row moves down each cycle;
  - double-click is the engage handler (`:899`).
- **The grey one-word lines (#313's open question): answered.** They are `partner-change` transcript entries
  (`main.js:305-310`, style `transcript-event`, `:124-129`).
  - Each completion returns to Idle (partner null). The next engage sets the partner again, so each re-engage writes
    one separator line holding the partner's call.
  - Same event, repeated; no fault.
- **The QSO block today:** Enable TX, Call CQ, Abort TX, the STATE line, the TX 1–3 message rows and the transcript
  (issue #314's description).

## 1. Requirements (for the Developer, via QA)

### Part A: #313, a repeat after completion

- **A1 Recent-completion register (a new daemon singleton, shared by the caller and the answerer).**
  - **What it records:** one entry per completed QSO, keyed `(partner base call, band, mode "FT8")`:
    - the completion UTC;
    - the last message we sent (`RR73` or `73`);
    - our TX frequency;
    - whether a record was logged (direct write or a save), and when.
  - The **base call** is the part before the first `/`, the same normalisation the engage path uses for our own call
    (`WebApp.cs:1663`, `ourBase = ourCallsign.Split('/')[0]`). A prefix form (`Q1/QAB1`) is not normalised; the
    Developer may share one helper with the engage path, and QA confirms it in (k).
  - Entries older than **10 minutes** (D2) are dropped. The register is in memory only (a daemon restart forgets it;
    stated in §6).
  - **Who records:**
    - every completion path in §0.2 writes its entry at completion;
    - `log-qso` and the direct ADIF writes set the logged flag;
    - band from `DeriveBand` of the record's dial frequency.
- **A2 Automatic RR73 re-send (D1 = Automatic).**
  - **When:** in the answerer's batch handler, when **all** of these hold:
    - the answerer is active and Idle, with no armed jump-in or pending target;
    - `tx.AutoAnswer` is true;
    - a decode in the batch is `OURCALL PARTNER R±NN` or `OURCALL PARTNER RRR` (the engage path's own classifiers);
    - the register holds that partner on the current band, completed **≤ 2 minutes** ago (the linger window, a
      decision value: 4 of his slots), with last message `RR73`;
    - fewer than **3** automatic re-sends have gone to that partner for this completion (a decision value: a stuck
      partner cannot keep us transmitting).
  - **Then:**
    - transmit `PARTNER OURCALL RR73` on our last TX frequency, in the opposite phase, through the normal
      `TransmitAsync` (so the interlock, the watchdog and #259's last-start rule all apply);
    - **no** `QsoComplete` transition, **no** `qsoReview`, **no** ADIF write;
    - one Information line, `QsoAnswererService: RR73 re-sent to <partner> (QSO completed at <hh:mm:ss>Z, already
      logged|not yet logged); re-send n/3.`;
    - one WS event `qsoResent { partner, message, completedAtUtc, logged }`.
  - A repeated `RR73` from the partner (he missed our `73`) is **not** answered automatically. It needs no reply in
    FT8 practice; stated so nobody adds it.
- **A3 Engage-decode on a just-completed partner (his double-click, unchanged as an action).**
  - When `engage-decode` resolves to `SendRr73` or `Send73` for a partner in the register (same band, within 10 min):
    - the transmission happens exactly as today;
    - the completion **does not** publish `qsoReview` and **does not** write ADIF;
    - it sends `qsoResent`, and the log line says so.
  - The abort-then-engage semantics and the validator are unchanged.
- **A4 The save guard (D2).** `POST /api/v1/tx/log-qso` gains an optional `confirmDuplicate` (bool, default false).
  - **When the register shows a logged record** for the same partner, band and mode within 10 minutes and
    `confirmDuplicate` is not true: **409** `{ "reason": "duplicate", "loggedAtUtc": … }`, and nothing is written.
  - With `confirmDuplicate: true`, it writes as today and logs one line saying a duplicate was confirmed.
  - **The dialog:** on that 409 it shows "Already logged at hh:mm:ssZ. Save another record?" with **Save anyway** and
    **Cancel**.
  - Direct writes (`QsoConfirmation` off) skip a duplicate silently with one Information line. Per A2/A3 they should
    never be reached for a re-send; this is the backstop.
- **A5 Transcript.** On `qsoResent`, the page appends one transcript line, `RR73 re-sent (QSO already logged)`, or
  `(… not yet logged)`, of kind `event`.
  - It does **not** append a `partner-change` separator for a re-send of the same partner (`main.js:305-310` gets the
    condition).

### Part B: #314, controls for the current QSO and a list that holds still

- **B1 Resend last: a new `POST /api/v1/tx/resend-last`.**
  - **What it does:** it arms the **last transmitted message** (`LastTxMessage`, already on the status) for the
    **start** of our next own-phase slot. It never fires late into a slot: if armed at or after **0.5 s** into an
    own slot, it waits for the next one (a decision value). This is the opposite of the double-click's late start,
    and the reason the control exists.
  - **Allowed when:**
    - `tx.AutoAnswer` is true (the same guard as Enable TX; it is an on-air action);
    - **and** either a QSO is in a `Wait*` state (an extra transmission of the step, the same text as the automatic
      retry, and it counts as one retry), or the register has a completion ≤ 2 minutes old (the post-completion
      case: RR73/73 again, no dialog, no ADIF, `qsoResent` as in A2).
  - **Refused when:** keyed or in a `Tx*` state (409 `transmitting`); nothing was sent (409 `nothing-to-resend`);
    TX disabled (409 `tx-disabled`).
  - Abort cancels an armed resend (like a jump-in, `QsoAnswererService.cs:296-310`).
  - Both services implement it; the router sends it to the active one (or the answerer after completion, as now).
- **B2 The current-QSO block.**
  - In the existing QSO block, a **Resend last** button showing the message it will send ("Resend: `QAB1 Q1AA RR73`").
    It is enabled only when B1 would accept, and shows "armed for hh:mm:ss" until it fires.
  - The STATE line also names the partner and the step (it already has the data: `currentTxPartner` and the state).
  - **No separate "Retry" button.** The daemon retries by itself (`retry n/N`), and Resend last covers a manual one.
    This is the Architect's call, open to his veto.
  - **TX 1–3 rows stay non-clickable in this change** (issue #314 item 3). They overlap B1, and choosing the next
    message by hand is a state-machine change, which #314 puts out of scope.
- **B3 The decode list holds still while pointed at, during a QSO (D3 + his addition).**
  - **When it applies:** only while a QSO is in progress, meaning the QSO state is **not `Idle`**. In Idle, rows
    arrive as today, pointer or not.
  - **While it applies and the pointer is over the decode list:** new batches are **held**, not dropped. A small
    badge at the top of the list shows "12 new". The held rows are inserted (in order, newest on top, the cap
    applied) when any of these happens:
    - the pointer leaves the list;
    - **15 s** have passed since the first held batch (a decision value: one FT8 cycle, so nothing waits longer than
      one cycle);
    - the QSO returns to Idle.
  - Touch: a tap does not "hover", so on touch devices nothing is held (#309 owns the mobile layout).
  - The double-click handler and the row content are unchanged.

## 2. Tests (unit only; the Developer writes them; fake clock and fake decodes, `Q`-calls only)

| id | arrange | assert |
|---|---|---|
| T1 auto re-send | completion with `QAB1`, then a batch `OURS QAB1 R-09` 60 s later, AutoAnswer on | one TX `QAB1 OURS RR73` at the batch; no `QsoComplete`, no `qsoReview`, no ADIF append; one `qsoResent`; one log line |
| T2 auto limits | the same repeat at 2 min 10 s; AutoAnswer off; a 4th repeat within 2 min; a different band | no TX in each case |
| T3 engage on a recent partner | `engage-decode` `OURS QAB1 R-09` 40 s after completion | TX as today; no `qsoReview`, no ADIF; `qsoResent` |
| T4 engage on an old partner | the same 11 min after completion | today's behaviour exactly (dialog or ADIF as configured) |
| T5 save guard | log-qso for `QAB1`, 20m; again 3 min later; again with `confirmDuplicate`; `QAB1` on 40m; `QAB1` 11 min later | 200; 409 `duplicate` + `loggedAtUtc`, nothing written; 200, written, one line; 200; 200 |
| T6 direct-write backstop | `QsoConfirmation` off, a forced second completion within 10 min | no second ADIF record; one line |
| T7 resend-last timing | armed at 0.2 s into an own slot; armed at 3 s into an own slot | fires in this slot from its start; fires at the next own slot's start, with **no** clip skipped |
| T8 resend-last guards | AutoAnswer off; keyed; nothing sent; abort after arming | 409 `tx-disabled`; 409 `transmitting`; 409 `nothing-to-resend`; nothing fires |
| T9 resend in Wait* | `WaitReport` with last message `OURS QAB1 -09` | one retransmission, counted as one retry |
| T10 JS hold | QSO not Idle, pointer over the list, 3 batches; then pointer leaves; and: QSO Idle with pointer over | rows held with badge "n new", inserted in order on leave; the 15 s cap; nothing held in Idle |
| T11 JS transcript | `qsoResent` for the current partner | one `event` line, no `partner-change` line |
| T12 regression | the existing answerer, caller, router, engage-decode, log-qso and web suites | unchanged and green |

## 3. QA steps

- **(k) review:**
  - grep every FILE:LINE in §0.2 on `origin/main` `ace3138a`;
  - confirm the base-call helper for A1;
  - read the 2026-11-28 log lines in §0.1 yourself (redacted on read; HK-037: nothing quoted with a call).
- **P1:** the OpenSpec change (suggested name `qso-repeat-and-controls`), `tasks.md`, the handoff (no local
  ASan/UBSan/fuzz), on branch `feat/qso-repeat-313-314` off `origin/main`. `VERSION` bumped per G9b; new FR numbers
  after the last on `main`.
- **P2:** HK-039 review, NFR-021 grep of the diff, the unfiltered suite, `pre_merge_check.py` before the push. One
  combined PR.

## 4. What stays as it is

- The QSO state machine's normal steps, the retry count and the watchdog.
- The validator, the abort semantics, D-CALLER-021 for ordinary engages, and #259's last-start rule.
- The interlock (a re-send goes through `KeyDownAsync`).
- The ADIF format.
- The decoder: no `native/` change, no shim bump.

## 5. One live check (reported, not a gate; his go; needs an antenna)

When a QSO happens on his station after the merge: if a partner repeats his report after RR73, the daemon re-sends
RR73 by itself about 1.8 s into the slot, and no second dialog opens. If no partner repeats within a week of normal
operating, nothing is run; the unit tests stand.

## 6. Limits, stated in the report

- **The register lives in memory.** After a daemon restart, a repeat or a second save within 10 minutes is not
  recognised (today's behaviour).
- **The 2-minute linger, the 3-re-send limit, the 0.5 s resend threshold and the 15 s hold cap are decision values.**
  None is measured.
- Whether a late-started RR73 is decodable at the far end is not measured here.

## 7. Decisions

- **D1, D2, D3 and the "only during a QSO" addition:** decided by the Captain on 2026-11-30 (above).
- **The Architect's calls, open to his veto:** the 2-minute linger, 3 automatic re-sends, no Retry button, TX 1–3
  rows not clickable, resend fires only at a slot start, and the 409 + "Save anyway" duplicate dialog.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| QR1 | QA's (k) finds every §0.2 FILE:LINE holds on `ace3138a` | 0.80 | C |
| QR2 | T7 (resend at a slot start, no clip skipped) passes on the Developer's first commit | 0.70 | C |
| QR3 | The premise "a start 3–6.5 s late is why the partner kept repeating" is right. It is **never scored** unless a later live case shows a partner copying an on-time re-send after missing late ones. | 0.50 | H |

*Architect. Docs only; `src/`/`native/` diff empty.*
