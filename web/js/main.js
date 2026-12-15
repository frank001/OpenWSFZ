/**
 * Main page logic.
 * - Initialises the live waterfall renderer (WaterfallRenderer).
 * - Connects the WebSocket client and updates the status bar.
 *
 * @module main
 */

import { connect }                                                          from './ws.js';
import { getConfig, getFrequencies, postTune, postAudioOffset,
         getTxStatus, postTxEnable, postTxDisable, postTxAbort,
         postTxSelectResponder, postTxCallCq, postTxStopCq, postTxHoundMode,
         postTxCallerPartnerSelect, getApiKey, redirectToLogin,
         getPropModes, postLogQso, postLogQsoRaw, postTxResendLast,
         postTxEngageDecode,
         getDecodeFilter, postDecodeFilter, getStatus, getNoiseHistory }     from './api.js';
import { createCoalescer, createEpoch, applyIfCurrent, isSameQso }           from './stateSync.js';
import { radioButtonState }                                                  from './radioLogic.js';
import { createDecodeHold }                                                  from './decodeHold.js';
import { PORTRAIT_QUERY, LANDSCAPE_QUERY, phoneLayout, isTouchPointer, isTap, tapToHz,
         waterfallSheetActions, rowSheetActions, readCollapsed, writeCollapsed, backdropShouldClose,
         WATERFALL_COLLAPSED_KEY, TRANSCRIPT_COLLAPSED_KEY,
         defaultWaterfallCollapsed, defaultTranscriptCollapsed,
         waterfallToggleAnchor }                                            from './phoneLayout.js';
import { stateLineText, resendButtonState, shouldAppendPartnerChange,
         resentTranscriptText, duplicateDialogText }                         from './qsoControls.js';
import { houndRefusalText, houndRowTexts, houndUiState, houndModeKind,
         shouldClearHoundRefusal, confirmDialogText }                           from './houndMode.js';
import { WaterfallRenderer }                                                 from './spectrum.js';
import { readStoredLinesPerRow, writeStoredLinesPerRow, historySpanText }     from './waterfallScale.js';
import { normaliseLinesPerRow }                                            from './waterfallHistory.js';
import { createCycleTimer }                                                  from './cycleTimer.js';
import { UNFILTERED_DECODE_FILTER }                                          from './decodeFilter.js';
import { classifyDecodeRow, applyDecodeRowClasses, foxRowTitle, showWorkedTag,
         WORKED_TAG_TITLE, isUnconfirmedRow, UNCONFIRMED_TAG, UNCONFIRMED_TITLE } from './decodeRowClasses.js';
import { isRowVisible, normaliseFilterText, readCallsignFilter, writeCallsignFilter,
         callsignFilterTooltip }                                              from './callsignFilter.js';
import { shouldCaptureDecode, buildTranscriptEntry, pushTranscriptEntry,
         hasEnteredNewActiveTxState, cacheRealRowText, pickRowText,
         TRANSCRIPT_LOG_MAX }                                               from './qsoTranscript.js';
import { describeAbortReason } from './pttReasons.js';
import { describeReadout, normaliseHistory, pushRow } from './noiseReadout.js';
import { extractCqCallsign } from './cqCaller.js';
import { applyActivePalette, applyEverywhere, clearPreviewProperties, PALETTE_EVENT } from './paletteLoader.js';

const MAX_DECODE_ROWS = 200;

// ── Active protocol (FR-044) ──────────────────────────────────────────────
/** Protocol used to filter the frequency list for the dropdown. */
const activeProtocol = 'FT8';

// ── Cached FT8 frequency list (task 8.1) ─────────────────────────────────
/**
 * @type {Array<{protocol: string, frequencyMHz: number, description: string}>}
 */
let cachedFt8Frequencies = [];

// ── Decode pipeline state ─────────────────────────────────────────────────
/** @type {boolean} Mirrors the server-side DecodingEnabled flag. */
let decodingEnabled = true;

// ── TX panel state (tasks 6.2–6.5, 7.1, 7.6) ────────────────────────────

/** Operator callsign read from config.tx.callsign on page load. */
let txCallsign = 'Q1OFZ';
/** FR-161: Hound mode is on and was started by a click on a Fox row (from the daemon's TX status). */
let currentHoundClickStarted = false;
/** FR-162: the stored setting "Show the Hound mode switch on the main page" (tx.showHoundSwitch). */
let houndSwitchSetting = false;
/** FR-165: the callsign filter text ('' = none); read by both places that set a row's `hidden`. */
let callsignFilterText = '';

/** Operator grid read from config.tx.grid on page load. */
let txGrid = 'JO33';

/** Current QSO controller state string (e.g. 'Idle', 'TxAnswer'). */
let currentTxState = 'Idle';

// FR-130: how often each piece of shared state was applied, so a late re-read can be told apart.
const txEpoch     = createEpoch();
const statusEpoch = createEpoch();
const filterEpoch = createEpoch();

/** Current active partner callsign, or null when Idle. */
let currentTxPartner = /** @type {string|null} */ (null);

/**
 * fix-tx-transcript-real-message (TX-D05): the real transmitted text for each of the three
 * TX message rows (index 0 = row 1/CQ-or-Answer, 1 = row 2/Report, 2 = row 3/RR73-or-73),
 * cached client-side the moment each row's `lastTxMessage` is first seen (design.md
 * "Decisions" — the daemon only ever exposes the single most recent transmission, so the
 * frontend remembers per-row history locally rather than asking the backend for it).
 * `null` for a row not yet reached this session — `renderMessageRows` falls back to the
 * static per-state template in that case. Reset to all-null whenever the tracked partner
 * changes or the state returns to Idle (see `renderTxPanel`), so a fresh QSO never inherits
 * a prior session's real report text.
 * @type {(string|null)[]}
 */
let realRowText = [null, null, null];

/** Whether tx.autoAnswer is enabled (mirrors the config flag). */
let currentAutoAnswerEnabled = false;

// Issues #313 and #314: what the Resend last button and the transcript need to know.
/** The last message the daemon reported sending. @type {string|null} */
let currentLastTxMessage = null;
/** When the last QSO completed (our RR73 or 73), page clock ms. @type {number|null} */
let lastCompletedAtMs = null;
/** The partner of the QSO that last ended. @type {{partner: string, atMs: number}|null} */
let lastEndedPartner = null;
/** The start of the own slot an armed Resend last will go out in, ms. @type {number|null} */
let resendArmedForMs = null;

/**
 * Whether the active QSO controller is currently inside its TransmitAsync/KeyDownAsync
 * bracket (dev-task 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A).
 * Mirrors the daemon's IQsoController.Keying signal. Together with
 * currentAutoAnswerEnabled this drives #tx-enable-btn's bright-red/dark-red colour —
 * see renderTxPanel. Defaults false ("armed but idle") until the first txState/tx-status
 * response carries a real value.
 */
let currentKeying = false;

/**
 * Current QSO controller role ('answerer' or 'caller').
 * Updated from txState WS events and the initial getTxStatus() response.
 * Controls TX panel message templates and decode-row highlighting.
 * @type {'answerer'|'caller'}
 */
let currentTxRole = 'answerer';

/**
 * Caller partner-select mode ('First' or 'None').
 * Populated from config.tx.callerPartnerSelect on page load.
 * When 'None', responder rows in the decode table get the decode-responder class
 * and a click handler that calls POST /api/v1/tx/select-responder.
 * @type {'First'|'None'}
 */
let currentCallerPartnerSelect = 'First';

// ── TX panel DOM elements ─────────────────────────────────────────────────

const txEnableBtnEl  = /** @type {HTMLButtonElement} */ (/** @type {unknown} */ (document.getElementById('tx-enable-btn')));
const txCallCqBtnEl  = /** @type {HTMLButtonElement} */ (/** @type {unknown} */ (document.getElementById('tx-call-cq-btn')));
const txAbortBtnEl   = /** @type {HTMLButtonElement} */ (/** @type {unknown} */ (document.getElementById('tx-abort-btn')));
const txStateDisplayEl = /** @type {HTMLElement} */ (document.getElementById('tx-state-display'));
const txMsg1El       = /** @type {HTMLElement} */ (document.getElementById('tx-msg-1'));
const txMsg2El       = /** @type {HTMLElement} */ (document.getElementById('tx-msg-2'));
const txMsg3El       = /** @type {HTMLElement} */ (document.getElementById('tx-msg-3'));

// QSO Transcript (FR-062) — unified sent/received/abort/partner-change log, superseding the
// prior abort-only "TX History" (FR-UX-002) section it replaced.
const txTranscriptSection = /** @type {HTMLElement} */ (document.getElementById('tx-transcript-section'));
const txTranscriptLogEl   = /** @type {HTMLOListElement} */ (document.getElementById('tx-transcript-log'));

// Pileup-mode toggle (FR-PILEUP-001)
const pileupModeRowEl    = /** @type {HTMLElement} */ (document.getElementById('pileup-mode-row'));
const pileupAutoSelectEl = /** @type {HTMLInputElement} */ (/** @type {unknown} */ (document.getElementById('pileup-auto-select')));

/** @type {import('./qsoTranscript.js').TranscriptEntry[]} */
const txTranscriptLog = [];

/** Maps a transcript entry kind to its direction-colorization CSS class (design.md Decision 6). */
const TRANSCRIPT_KIND_CLASS = {
  sent:            'transcript-sent',
  received:        'transcript-received',
  abort:           'transcript-event',
  'partner-change': 'transcript-event',
};

/**
 * Appends an entry to the QSO Transcript (newest on top) and refreshes the DOM list.
 * Capped at TRANSCRIPT_LOG_MAX entries; oldest entries are dropped (design.md Decision 5).
 * Folds the prior abort-only log (FR-UX-002) and the new sent/received/partner-change kinds
 * into one unified, chronological list (design.md Decision 4).
 * @param {import('./qsoTranscript.js').TranscriptEntryKind} kind
 * @param {string}      text     - Message text, abort reason, or partner-change note.
 * @param {string|null} partner  - Partner callsign at the time of the entry, or null.
 */
function appendTranscriptEntry(kind, text, partner) {
  const entry = buildTranscriptEntry(kind, text, partner);
  pushTranscriptEntry(txTranscriptLog, entry, TRANSCRIPT_LOG_MAX);

  if (txTranscriptLogEl) {
    // Use textContent throughout, not innerHTML — a 'received' entry's text is a raw FT8
    // message and, per handleDecodes' own Type-5 free-text caveat, may legally contain
    // characters that are valid HTML (<, >, &, ") and must never be parsed as markup.
    txTranscriptLogEl.innerHTML = '';
    for (const e of txTranscriptLog) {
      const li = document.createElement('li');
      li.className = TRANSCRIPT_KIND_CLASS[e.kind];

      const ts = document.createElement('span');
      ts.className   = 'tx-transcript-ts';
      ts.textContent = e.isoTs;

      li.appendChild(ts);
      li.appendChild(document.createTextNode(' — ' + e.text));
      txTranscriptLogEl.appendChild(li);
    }
  }
  if (txTranscriptSection) txTranscriptSection.hidden = false;
}

// ── TX panel render functions (tasks 6.3, 6.4) ───────────────────────────

/**
 * Compute and render the three standard FT8 message rows.
 * Row text is computed from `partner`, `txCallsign`, and `txGrid`.
 * Active row highlighting is driven by `state` and `role`.
 * Rows are greyed out when `autoAnswerEnabled` is false.
 *
 * Answerer templates (role === 'answerer'):
 *   Row 1 — TxAnswer:  {partner} {callsign} {grid}
 *   Row 2 — TxReport:  {partner} {callsign} R+00
 *   Row 3 — Tx73:      {partner} {callsign} 73
 *
 * Caller templates (role === 'caller'):
 *   Row 1 — TxCq (mapped to TxAnswer proxy): CQ {callsign} {grid}
 *   Row 2 — TxReport:                        {partner} {callsign} +00
 *   Row 3 — TxRr73 (mapped to Tx73 proxy):   {partner} {callsign} RR73
 *
 * qso-transcript-panel (FR-062): also logs a 'sent' transcript entry exactly once per actual
 * transmission step — when `state` differs from `prevState` AND is a member of the role's
 * `activeStates` (design.md Decision 2). `prevState` defaults to `state` itself (no-op: no
 * entry logged) for callers that are merely re-rendering the current state rather than
 * reacting to a genuine `txState` transition (e.g. the post-config-load refresh in
 * `applyConfig`).
 *
 * @param {string|null}      partner
 * @param {string}           state
 * @param {boolean}          autoAnswerEnabled
 * @param {'answerer'|'caller'} [role]
 * @param {string}           [prevState]  - The state immediately prior to this render; defaults
 *                                          to `state` (no transition, so no entry is logged).
 * @param {string|null}      [lastTxMessage] - fix-tx-transcript-real-message (TX-D05): the real
 *                                          text of the most recently transmitted message
 *                                          (`IQsoController.LastTxMessage`, threaded through the
 *                                          `txState` WS push / `tx/status` response), or `null`/
 *                                          absent if nothing has been transmitted yet.
 */
function renderMessageRows(partner, state, autoAnswerEnabled, role, prevState = state, lastTxMessage = null) {
  const effectiveRole = role ?? currentTxRole;
  const p = partner ?? '———';

  /** @type {string[]} */
  let texts;
  /** @type {string[]} */
  let activeStates;

  if (effectiveRole === 'hound') {
    texts = houndRowTexts(p, txCallsign, txGrid);
    activeStates = ['TxAnswer', 'TxReport', 'Tx73'];   // Tx73 is never entered
  } else if (effectiveRole === 'caller') {
    texts = [
      `CQ ${txCallsign} ${txGrid}`,    // Tx 1 — CQ      (TxCq)
      `${p} ${txCallsign} +00`,         // Tx 2 — Report  (TxReport)
      `${p} ${txCallsign} RR73`,        // Tx 3 — RR73    (TxRr73)
    ];
    activeStates = ['TxCq', 'TxReport', 'TxRr73'];
  } else {
    texts = [
      `${p} ${txCallsign} ${txGrid}`,   // Tx 1 — Answer  (TxAnswer)
      `${p} ${txCallsign} R+00`,         // Tx 2 — Report  (TxReport)
      `${p} ${txCallsign} 73`,           // Tx 3 — 73      (Tx73)
    ];
    activeStates = ['TxAnswer', 'TxReport', 'Tx73'];
  }

  const enteredNewActiveState = hasEnteredNewActiveTxState(prevState, state, activeStates);

  // fix-tx-transcript-real-message (TX-D05): cache the real transmitted text for whichever row
  // just became active, before rendering rows below, so this same render call already shows it
  // instead of the stale/generic template (design.md "Decisions" — frontend-cached, per-row).
  // Pure logic lives in qsoTranscript.js (DOM-free, unit-testable) — this is DOM rendering only.
  realRowText = cacheRealRowText(realRowText, prevState, state, activeStates, lastTxMessage);

  const rows = [txMsg1El, txMsg2El, txMsg3El];

  rows.forEach((row, i) => {
    if (!row) return;

    // Update text content — prefer the real transmitted text once we've seen one for this
    // row this session; fall back to the template for a row not yet reached (TX-D05).
    const textSpan = row.querySelector('.tx-msg-text');
    if (textSpan) textSpan.textContent = pickRowText(realRowText, texts, i);

    // Active row highlight
    if (state === activeStates[i]) {
      row.classList.add('tx-msg-active');
    } else {
      row.classList.remove('tx-msg-active');
    }

    // Muted when disarmed
    if (autoAnswerEnabled) {
      row.classList.remove('tx-msg-muted');
    } else {
      row.classList.add('tx-msg-muted');
    }
  });

  // qso-transcript-panel (FR-062): log the sent message exactly once per actual transmission
  // step (design.md Decision 2) — including a caller's initial partner-less "CQ …" (Tx 1).
  // TX-D05: logs the real transmitted text (same value now driving the row's own display)
  // once available, instead of the unconditional static template.
  if (enteredNewActiveState) {
    const activeIndex = activeStates.indexOf(state);
    appendTranscriptEntry('sent', pickRowText(realRowText, texts, activeIndex), currentTxPartner);
  }
}

/**
 * Render the full TX panel: button label/style, state display, and message rows.
 *
 * @param {string}                  state              - QsoState string (e.g. 'Idle', 'TxAnswer')
 * @param {string|null}             partner            - Active partner callsign or null
 * @param {boolean}                 autoAnswerEnabled  - Whether tx.autoAnswer is true
 * @param {'answerer'|'caller'|undefined} [role]       - Controller role; falls back to currentTxRole
 * @param {boolean|undefined}       [keying]            - IQsoController.Keying; falls back to currentKeying
 * @param {string|null|undefined}   [lastTxMessage]     - IQsoController.LastTxMessage (TX-D05);
 *                                                        `null`/undefined if nothing transmitted yet.
 */
function renderTxPanel(state, partner, autoAnswerEnabled, role, keying, lastTxMessage) {
  txEpoch.bump();   // FR-130: a re-read that started before this is out of date
  // Capture previous state/partner before overwriting — used below for the D-CALLER-008 sweep
  // and the qso-transcript-panel (FR-062) sent-message/partner-change detection respectively.
  const prevState   = currentTxState;
  const prevPartner = currentTxPartner;

  // Issues #313/#314: remember the last message, when a QSO completed and who it was with.
  if (lastTxMessage) currentLastTxMessage = lastTxMessage;
  if (state === 'Idle' && prevState !== 'Idle') {
    if (/ (RR73|73)$/.test(currentLastTxMessage ?? '')) lastCompletedAtMs = Date.now();
    if (prevPartner) lastEndedPartner = { partner: prevPartner, atMs: Date.now() };
  }
  decodeHold.setQsoState(state);

  // Persist for subsequent partial updates (e.g. WS txState without config change).
  currentTxState           = state;
  currentAutoAnswerEnabled = autoAnswerEnabled;
  if (role) currentTxRole  = role;
  const effectiveKeying = keying ?? currentKeying;
  currentKeying = effectiveKeying;

  // Track partner for TX panel state display and message row templates.
  currentTxPartner = partner;

  // fix-tx-transcript-real-message (TX-D05): clear any real per-row text cached from a prior
  // QSO before a fresh one starts (new partner arriving, or a return to Idle), so a new session
  // never shows a stale report left over from whichever partner/exchange came before.
  if ((partner != null && partner !== prevPartner) || (state === 'Idle' && prevState !== 'Idle')) {
    realRowText = [null, null, null];
  }

  // qso-transcript-panel (FR-062): partner-change separator, appended before any
  // sent/received entry for the new partner in this same event-handling pass (design.md
  // Decision 5 / task 4.7).
  // A re-engage of the partner whose QSO just ended (a re-send) is not a new partner (issue #313).
  if (shouldAppendPartnerChange(partner, prevPartner, lastEndedPartner, Date.now())) {
    appendTranscriptEntry('partner-change', partner, partner);
  }

  // ── Enable/Disable toggle button ─────────────────────────────────────
  // D-TX-UI-002: label is always "Enable TX"; red background alone signals the armed state.
  // FR-TX-UI-004 (tx-state-indicators): dark red when armed-idle, bright red when armed AND
  // actively keying (dev-task 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A
  // supersedes the prior state-string-prefix derivation, tx-state-indicators spec.md
  // Decision 2 — Keying is ground truth: true only while the daemon is actually inside its
  // TransmitAsync/KeyDownAsync bracket, so it can't under-report a retransmit the way the
  // old state-prefix check could).
  if (txEnableBtnEl) {
    txEnableBtnEl.textContent = 'Enable TX';
    if (autoAnswerEnabled) {
      txEnableBtnEl.classList.add('tx-btn-armed');
    } else {
      txEnableBtnEl.classList.remove('tx-btn-armed');
    }

    if (autoAnswerEnabled && effectiveKeying) {
      txEnableBtnEl.classList.add('tx-btn-transmitting');
    } else {
      txEnableBtnEl.classList.remove('tx-btn-transmitting');
    }
  }

  // ── Call CQ button — enable/disable + label + engaged colour ─────────
  // web-frontend "TX panel — Call CQ button" (f-004-operator-visibility-improvements):
  // supersedes the old `disabled = (state !== 'Idle')` gating. While role === 'caller'
  // the button stays enabled throughout the session ("Stop CQ" → graceful stop, task 3.9);
  // it is disabled only when the answerer role is mid-QSO (role !== 'caller' && state !== 'Idle').
  // currentTxRole has already been updated above (if role was supplied this call).
  // tx-state-indicators: bright green (`tx-call-cq-armed`) whenever engaged
  // (role === 'caller' && autoAnswerEnabled), independent of the disabled/label state above —
  // this can be true even at state === 'Idle' (a caller-role daemon armed but not yet
  // transmitting), so it is computed separately from isCallerEngaged.
  if (txCallCqBtnEl) {
    const isCallerEngaged = currentTxRole === 'caller' && state !== 'Idle';

    // FR-154: calling CQ is refused in Hound mode.
    txCallCqBtnEl.disabled    = currentTxRole === 'hound' || ((currentTxRole !== 'caller') && (state !== 'Idle'));
    txCallCqBtnEl.textContent = isCallerEngaged ? 'Stop CQ' : 'Call CQ';

    if (currentTxRole === 'caller' && autoAnswerEnabled) {
      txCallCqBtnEl.classList.add('tx-call-cq-armed');
    } else {
      txCallCqBtnEl.classList.remove('tx-call-cq-armed');
    }
  }

  // ── State display ─────────────────────────────────────────────────────
  if (txStateDisplayEl) {
    if (!state || state === 'Idle') {
      txStateDisplayEl.textContent = 'Idle';
      txStateDisplayEl.className   = 'tx-state-idle';
    } else {
      txStateDisplayEl.textContent = partner ? stateLineText(state, partner) : state;
      txStateDisplayEl.className   = 'tx-state-working';
    }
  }

  updateResendButton();

  // ── Hound mode (FR-154) ──────────────────────────────────────────────
  if (currentTxRole !== 'hound') currentHoundClickStarted = false;
  updateHoundUi();
  // Not on every render: a pick refused during an engagement, or a click-start refused while Hound mode is off, must stay readable.
  if (shouldClearHoundRefusal({ houndActive: currentTxRole === 'hound', partner, prevPartner })) showHoundRefusal(null);

  // ── Pileup-mode toggle (FR-PILEUP-001) ───────────────────────────────
  // currentTxRole has already been updated above (if role was supplied).
  if (pileupModeRowEl) {
    pileupModeRowEl.hidden = (currentTxRole !== 'caller');
  }
  if (pileupAutoSelectEl) {
    pileupAutoSelectEl.checked = (currentCallerPartnerSelect === 'First');
  }

  // ── Message rows ─────────────────────────────────────────────────────
  renderMessageRows(partner, state, autoAnswerEnabled, role ?? currentTxRole, prevState, lastTxMessage ?? null);

  // D-CALLER-008: Sweep stale decode-responder rows when WaitAnswer begins.
  // Rows from prior WaitAnswer sessions carry the decode-responder class but
  // have stale responseCycleStartUtc values.  Clearing them here ensures only
  // rows created in the new WaitAnswer window are teal and single-click-selectable.
  // Note: rows are NOT cleared on WaitAnswer exit so the operator can still
  // double-click them (D-CALLER-012) to abort and re-engage.
  if (prevState !== 'WaitAnswer' && state === 'WaitAnswer') {
    decodesBody.querySelectorAll('tr.decode-responder').forEach(row => {
      row.classList.remove('decode-responder');
      row.style.cursor        = '';
      row.style.pointerEvents = 'none';
    });
  }
}

// ── CQ / partner interaction helpers ─────────────────────────────────────

/**
 * Convert a DecodeResult `time` field ("HH:mm:ss" UTC) to an ISO 8601 UTC string
 * suitable for use as `cqCycleStartUtc` in the answer-cq request body.
 * Approximates the date as today UTC.  Corner case near midnight UTC is acceptable.
 * @param {string} ft8Time  "HH:mm:ss" UTC cycle start from a DecodeResult.
 * @returns {string}  e.g. "2026-06-22T17:29:15Z"
 */
function parseFt8CycleStartUtc(ft8Time) {
  const now = new Date();
  const [h, m, s] = ft8Time.split(':');
  const year  = now.getUTCFullYear();
  const month = String(now.getUTCMonth() + 1).padStart(2, '0');
  const day   = String(now.getUTCDate()).padStart(2, '0');
  return `${year}-${month}-${day}T${h}:${m}:${s}Z`;
}

/**
 * The inputs `classifyDecodeRow` needs, read from the live TX state (decodeRowClasses.js).
 * @returns {import('./decodeRowClasses.js').DecodeRowContext}
 */
function decodeRowContext() {
  return {
    txCallsign:    txCallsign ?? '',
    role:          currentTxRole,
    state:         currentTxState,
    partnerSelect: currentCallerPartnerSelect,
  };
}

// ── decode-panel-filtering: filter state and popup UI ───────────────────────
//
// `isDecodeVisible` and `UNFILTERED_DECODE_FILTER` live in ./decodeFilter.js (a DOM-free
// module) so the visibility predicate can be exercised directly by `node --test` without a
// browser — see decodeFilter.test.js and design.md Decision 2's drift-risk mitigation.

/** @type {import('./decodeFilter.js').DecodeFilterState} */
let currentDecodeFilter = { ...UNFILTERED_DECODE_FILTER };

// Distinct attribute values seen this session (design.md Decision 4: "session-seen", not just
// the currently-rendered/MAX_DECODE_ROWS-capped row list — a value that has scrolled off the
// table is still offered as a filter checkbox).
//
// fix-decode-filter-new-value-admission: this client-side tracking is for popup checkbox
// candidates ONLY — it is NOT load-bearing for filter correctness. The daemon is authoritative
// for admitting a previously-unseen value into a narrowed axis (IDecodeFilterStore.AdmitNewValues,
// design.md Decision 1/2 of that change) and pushes the corrected DecodeFilterState to every tab
// via the existing `decodeFilterChanged` WebSocket event, regardless of what this tab's own
// seen-sets happen to contain (or whether any tab is even open — the daemon can run headless).
const seenEntities   = /** @type {Set<string>} */ (new Set());
const seenContinents = /** @type {Set<string>} */ (new Set());
const seenCqZones    = /** @type {Set<number>} */ (new Set());
const seenItuZones   = /** @type {Set<number>} */ (new Set());

/**
 * Re-evaluates every currently-rendered decode row against `currentDecodeFilter`, showing or
 * hiding each one accordingly. Called after any filter change — this tab's own edit or a
 * `decodeFilterChanged` event from another tab — so already-rendered rows never go stale.
 */
function reapplyDecodeFilterToRenderedRows() {
  for (const row of decodesBody.querySelectorAll('tr')) {
    const decode = /** @type {any} */ (row).__decode;
    if (!decode) continue; // the placeholder "no data yet" row never carries __decode
    row.hidden = !isRowVisible(decode, currentDecodeFilter, callsignFilterText, txCallsign);
  }
  updateFilterHeaderStyles();
}

/**
 * Bolds each filterable column header whose axis is currently restricting anything (an
 * attribute allow-list and/or a worked-before tri-state narrower than "everything"), so the
 * operator can see at a glance which columns have an active filter without opening every popup.
 * Called from inside `reapplyDecodeFilterToRenderedRows()` so every `currentDecodeFilter`
 * mutation (local edit or a `decodeFilterChanged` broadcast from another tab) keeps this in sync.
 */
function updateFilterHeaderStyles() {
  for (const axis of Object.values(FILTER_AXES)) {
    const headerEl = document.getElementById(axis.headerId);
    if (!headerEl) continue;
    const active = currentDecodeFilter[axis.statesField] != null ||
      (axis.attributeField && currentDecodeFilter[axis.attributeField] != null);
    headerEl.classList.toggle('filter-axis-active', !!active);
  }
}

// ── Column-header filter popup ──────────────────────────────────────────────

/**
 * @typedef {{headerId: string, attributeField: string|null, statesField: string,
 *            seen: () => Set<string|number>, label: string}} FilterAxisConfig
 */
// Each axis's `seen` set only populates this tab's popup checkbox candidate list — it plays no
// role in whether a value is admitted into `currentDecodeFilter`'s allow-list (see the
// fix-decode-filter-new-value-admission note above `seenEntities`).
/** @type {Record<string, FilterAxisConfig>} */
const FILTER_AXES = {
  ctc:  { headerId: 'col-ctc',  attributeField: null,               statesField: 'contactStates',   seen: () => new Set(),      label: 'Ctc (Contact)' },
  dxcc: { headerId: 'col-dxcc', attributeField: 'allowedEntities',   statesField: 'countryStates',   seen: () => seenEntities,   label: 'DXCC (Country)' },
  cnt:  { headerId: 'col-cnt',  attributeField: 'allowedContinents', statesField: 'continentStates', seen: () => seenContinents, label: 'Cnt (Continent)' },
  cqz:  { headerId: 'col-cqz',  attributeField: 'allowedCqZones',    statesField: 'cqZoneStates',    seen: () => seenCqZones,    label: 'CQz (CQ Zone)' },
  itz:  { headerId: 'col-itz',  attributeField: 'allowedItuZones',   statesField: 'ituZoneStates',   seen: () => seenItuZones,   label: 'ITz (ITU Zone)' },
};

const WORKED_BEFORE_OPTIONS = [
  { value: 'never',         label: 'Never worked' },
  { value: 'differentBand', label: 'Worked — different band' },
  { value: 'thisBand',      label: 'Worked — this band' },
];

const decodeFilterPopupEl = /** @type {HTMLElement} */ (document.getElementById('decode-filter-popup'));

/** Pushes `currentDecodeFilter` to the daemon. Errors are logged, not surfaced to the operator —
 *  the checkbox state (already applied locally) reflects intent even if the POST fails; the
 *  next successful GET/broadcast reconciles it. */
async function commitDecodeFilterChange() {
  try {
    await postDecodeFilter(currentDecodeFilter);
  } catch (err) {
    console.error('POST /api/v1/decode-filter failed:', err);
  }
}

/**
 * Builds/refreshes the popup body for `axisKey` and shows it anchored under the clicked header.
 * @param {string} axisKey
 * @param {HTMLElement} anchorEl
 */
function openFilterPopup(axisKey, anchorEl) {
  const axis = FILTER_AXES[axisKey];
  decodeFilterPopupEl.innerHTML = '';
  decodeFilterPopupEl.dataset.axis = axisKey;

  const title = document.createElement('div');
  title.className = 'decode-filter-popup-title';
  title.textContent = axis.label;
  decodeFilterPopupEl.appendChild(title);

  // ── Attribute allow-list section (absent for Ctc — no small enumerable value-set) ──
  if (axis.attributeField) {
    const attributeField = axis.attributeField;
    const section = document.createElement('div');
    section.className = 'decode-filter-popup-section';

    const values = [...axis.seen()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
    if (values.length === 0) {
      const empty = document.createElement('div');
      empty.className = 'decode-filter-popup-empty';
      empty.textContent = 'No values decoded yet this session.';
      section.appendChild(empty);
    } else {
      const selectRow = document.createElement('div');
      selectRow.className = 'decode-filter-popup-select-row';

      const selectAllBtn = document.createElement('button');
      selectAllBtn.type = 'button';
      selectAllBtn.textContent = 'Select All';
      selectAllBtn.addEventListener('click', () => {
        for (const cb of section.querySelectorAll('input[type=checkbox]')) {
          /** @type {HTMLInputElement} */ (cb).checked = true;
        }
        currentDecodeFilter = { ...currentDecodeFilter, [attributeField]: null };
        reapplyDecodeFilterToRenderedRows();
        commitDecodeFilterChange();
      });

      const selectNoneBtn = document.createElement('button');
      selectNoneBtn.type = 'button';
      selectNoneBtn.textContent = 'Select None';
      selectNoneBtn.addEventListener('click', () => {
        for (const cb of section.querySelectorAll('input[type=checkbox]')) {
          /** @type {HTMLInputElement} */ (cb).checked = false;
        }
        currentDecodeFilter = { ...currentDecodeFilter, [attributeField]: [] };
        reapplyDecodeFilterToRenderedRows();
        commitDecodeFilterChange();
      });

      selectRow.appendChild(selectAllBtn);
      selectRow.appendChild(selectNoneBtn);
      section.appendChild(selectRow);

      const currentSet = /** @type {Array<string|number>|null} */ (currentDecodeFilter[attributeField]);
      for (const value of values) {
        const row = document.createElement('label');
        row.className = 'decode-filter-popup-row';
        const cb = document.createElement('input');
        cb.type = 'checkbox';
        cb.checked = currentSet === null || currentSet.includes(value);
        cb.addEventListener('change', () => {
          const checkboxes = [...section.querySelectorAll('input[type=checkbox]')];
          const allChecked = checkboxes.every(c => /** @type {HTMLInputElement} */ (c).checked);
          currentDecodeFilter = {
            ...currentDecodeFilter,
            [attributeField]: allChecked
              ? null
              : values.filter((_, i) => /** @type {HTMLInputElement} */ (checkboxes[i]).checked),
          };
          reapplyDecodeFilterToRenderedRows();
          commitDecodeFilterChange();
        });
        row.appendChild(cb);
        row.appendChild(document.createTextNode(' ' + value));
        section.appendChild(row);
      }
    }
    decodeFilterPopupEl.appendChild(section);
  }

  // ── Worked-before tri-state section (every axis, including Ctc) ────────────────────
  {
    const statesField = axis.statesField;
    const wbSection = document.createElement('div');
    wbSection.className = 'decode-filter-popup-section';
    const wbCurrentSet = /** @type {string[]|null} */ (currentDecodeFilter[statesField]);
    for (const opt of WORKED_BEFORE_OPTIONS) {
      const row = document.createElement('label');
      row.className = 'decode-filter-popup-row';
      const cb = document.createElement('input');
      cb.type = 'checkbox';
      cb.checked = wbCurrentSet === null || wbCurrentSet.includes(opt.value);
      cb.addEventListener('change', () => {
        const checkboxes = [...wbSection.querySelectorAll('input[type=checkbox]')];
        const allChecked = checkboxes.every(c => /** @type {HTMLInputElement} */ (c).checked);
        currentDecodeFilter = {
          ...currentDecodeFilter,
          [statesField]: allChecked
            ? null
            : WORKED_BEFORE_OPTIONS
                .filter((_, i) => /** @type {HTMLInputElement} */ (checkboxes[i]).checked)
                .map(o => o.value),
        };
        reapplyDecodeFilterToRenderedRows();
        commitDecodeFilterChange();
      });
      row.appendChild(cb);
      row.appendChild(document.createTextNode(' ' + opt.label));
      wbSection.appendChild(row);
    }
    decodeFilterPopupEl.appendChild(wbSection);
  }

  const closeBtn = document.createElement('button');
  closeBtn.type = 'button';
  closeBtn.className = 'decode-filter-popup-close';
  closeBtn.textContent = 'Close';
  closeBtn.addEventListener('click', closeFilterPopup);
  decodeFilterPopupEl.appendChild(closeBtn);

  // Position under the clicked header.
  const rect = anchorEl.getBoundingClientRect();
  decodeFilterPopupEl.style.top  = `${rect.bottom + window.scrollY}px`;
  decodeFilterPopupEl.style.left = `${rect.left + window.scrollX}px`;
  decodeFilterPopupEl.hidden = false;
}

function closeFilterPopup() {
  decodeFilterPopupEl.hidden = true;
  delete decodeFilterPopupEl.dataset.axis;
}

/** Re-renders the currently-open popup (if any) so it reflects a filter change from another tab. */
function refreshOpenFilterPopupIfAny() {
  const axisKey = decodeFilterPopupEl.dataset.axis;
  if (!axisKey || decodeFilterPopupEl.hidden) return;
  const headerEl = document.getElementById(FILTER_AXES[axisKey].headerId);
  if (headerEl) openFilterPopup(axisKey, headerEl);
}

/** Wires column-header click handlers and fetches the daemon's current filter state. */
function initDecodeFilter() {
  for (const [axisKey, axis] of Object.entries(FILTER_AXES)) {
    const headerEl = document.getElementById(axis.headerId);
    if (!headerEl) continue;
    headerEl.style.cursor = 'pointer';
    headerEl.addEventListener('click', () => {
      if (!decodeFilterPopupEl.hidden && decodeFilterPopupEl.dataset.axis === axisKey) {
        closeFilterPopup();
      } else {
        openFilterPopup(axisKey, headerEl);
      }
    });
  }

  // Close on outside click (but not on a header click, which toggles independently above,
  // or a click inside the popup itself, which drives its own checkbox/close handlers).
  document.addEventListener('click', (ev) => {
    if (decodeFilterPopupEl.hidden) return;
    const target = /** @type {Node} */ (ev.target);
    if (decodeFilterPopupEl.contains(target)) return;
    if (target instanceof HTMLElement && target.classList.contains('filterable-col')) return;
    closeFilterPopup();
  });
}

// ── Decoded-messages table ────────────────────────────────────────────────

const decodesBody = /** @type {HTMLTableSectionElement} */ (document.getElementById('decodes-body'));

// ── FR-165: callsign text filter (display only; no API, no daemon state) ───────────────────────
// Combined with the decode filter at both `hidden` sites (reapplyDecodeFilterToRenderedRows and handleDecodes).
// Kept in sessionStorage so it survives a reload of this tab and nothing else.

function initCallsignFilter() {
  const input    = /** @type {HTMLInputElement|null} */ (document.getElementById('callsign-filter'));
  const clearBtn = document.getElementById('callsign-filter-clear');
  const chip     = document.getElementById('callsign-filter-chip');
  const chipText = document.getElementById('callsign-filter-chip-text');
  const chipClr  = document.getElementById('callsign-filter-chip-clear');
  if (!input || !clearBtn) return;

  const store = (() => { try { return window.sessionStorage; } catch { return null; } })();

  function showState() {
    const active = callsignFilterText !== '';
    input.classList.toggle('active', active);
    input.title = callsignFilterTooltip(callsignFilterText);
    clearBtn.hidden = !active;
    if (chip && chipText) {
      chip.hidden = !active;                       // CSS shows it only while the waterfall bar is collapsed
      chipText.textContent = `Filter: ${callsignFilterText}`;
    }
  }

  /** @param {string} raw */
  function setText(raw, { writeBox = true } = {}) {
    callsignFilterText = normaliseFilterText(raw);
    if (writeBox && input.value !== callsignFilterText) input.value = callsignFilterText;
    writeCallsignFilter(store, callsignFilterText);
    showState();
    reapplyDecodeFilterToRenderedRows();
  }

  function clear() { setText(''); }

  // Typing applies at once, to the rows already on screen as well as new ones (no debounce, design D3).
  input.addEventListener('input', () => setText(input.value));
  input.addEventListener('keydown', (ev) => {
    ev.stopPropagation();                          // a letter typed here never reaches a page shortcut
    if (ev.key === 'Escape') { ev.preventDefault(); clear(); }
  });
  clearBtn.addEventListener('click', () => { clear(); input.focus(); });
  chipClr?.addEventListener('click', clear);

  callsignFilterText = readCallsignFilter(store);
  input.value = callsignFilterText;
  showState();
}
initCallsignFilter();

/**
 * Create a table cell with safely-escaped text content.
 * Using textContent prevents XSS from FT8 Type 5 (free-text) messages that
 * may contain HTML-significant characters such as <, >, &, and ".
 *
 * @param {string} text
 * @returns {HTMLTableCellElement}
 */
function makeCell(text) {
  const td = document.createElement('td');
  td.textContent = text;
  return td;
}

/**
 * Creates a readonly indicator cell for the worked-before Ctc/DXCC/Cnt/CQz/ITz columns
 * (qso-confirmation / qso-confirmation-band-awareness capabilities). Renders a tri-state glyph
 * from the wire value `"never"` / `"differentBand"` / `"thisBand"`:
 * - `"never"` (or absent/unrecognised) → empty cell.
 * - `"differentBand"` → a distinct "worked, different band" glyph.
 * - `"thisBand"` → the green checkmark glyph (unchanged from the prior binary implementation's
 *   "worked" rendering).
 * A plain `<span>` — nothing to disable, no click/change handler — carried forward from
 * design.md Decision 7 (a disabled checkbox's browser-suppressed `accent-color` made the
 * checked state illegible against the dark theme).
 *
 * @param {'never'|'differentBand'|'thisBand'|undefined|null} state
 * @returns {HTMLTableCellElement}
 */
function makeWorkedBeforeCell(state) {
  const td = document.createElement('td');
  const span = document.createElement('span');
  if (state === 'thisBand') {
    span.className = 'worked-before-mark worked-before-mark-this-band';
    span.textContent = '✓';
  } else if (state === 'differentBand') {
    span.className = 'worked-before-mark worked-before-mark-different-band';
    span.textContent = '●';
  } else {
    span.className = 'worked-before-mark';
    span.textContent = '';
  }
  td.appendChild(span);
  return td;
}

/**
 * Formats a decode row's advisory `region` field for display (region-lookup capability).
 * - Synthetic region (NFR-021, R&R Study test traffic): the entity label verbatim, no continent.
 * - Recognised region: "{continent} — {entity}".
 * - Unresolved / absent: "Unknown".
 *
 * @param {{continent?: string|null, entity: string, synthetic: boolean}|null|undefined} region
 * @returns {string}
 */
function formatRegion(region) {
  if (!region) return 'Unknown';
  if (region.synthetic) return region.entity;
  return region.continent ? `${region.continent} — ${region.entity}` : region.entity;
}

/**
 * Handle a `decode` WebSocket event.
 * Prepends one row per result, removes the placeholder row on first decode,
 * and caps the table at MAX_DECODE_ROWS.
 *
 * @param {Array<{time:string, snr:number, dt:number, freqHz:number, message:string, band?:string|null, region?:{continent?:string|null, entity:string, synthetic:boolean}|null, workedBefore?:{contact:string, country:string, continent:string, cqZone:string, ituZone:string}|null}>} results
 */
// ── Decode list hold (issue #314, FR-126) ────────────────────────────────

/** New rows wait while a QSO is in progress and the pointer is over the list (never on touch). */
const decodeHold = createDecodeHold({
  isTouch: !!(window.matchMedia && window.matchMedia('(hover: none)').matches),
  onRelease: (batches) => {
    for (const b of batches) handleDecodes(b);   // oldest first: the newest ends on top
  },
  onChange: (rows) => {
    const badge = document.getElementById('decode-hold-badge');
    if (!badge) return;
    badge.textContent = `${rows} new`;
    badge.hidden = rows === 0;
  },
});

/** Entry point of the decode event: hold the batch or render it now. @param {any[]} results */
function offerDecodes(results) {
  if (!results || results.length === 0) return;
  if (decodeHold.offer(results, results.length, Date.now())) return;
  handleDecodes(results);
}

const decodesPanelEl = document.getElementById('decodes-panel');
decodesPanelEl?.addEventListener('pointerenter', (e) => {
  if (e.pointerType !== 'touch') decodeHold.setPointerOver(true);
});
decodesPanelEl?.addEventListener('pointerleave', () => decodeHold.setPointerOver(false));
setInterval(() => { decodeHold.tick(Date.now()); updateResendButton(); }, 1000);

// ── Touch input and the phone layout (issue #309, FR-127) ────────────────
//
// THE DESKTOP MUST NOT CHANGE: everything here is gated on a touch pointer (design D2: the
// pointerType of the last pointerdown, never the width and never dblclick) or on a phone layout.
// A mouse keeps today's handlers on any screen size.

/** pointerType of the last pointerdown on the decode list. */
let lastListPointerType = 'mouse';
/** True while a sheet button re-dispatches the desktop handler, so the touch gate lets it through. */
let sheetDispatching = false;

decodesPanelEl?.addEventListener('pointerdown', (e) => {
  lastListPointerType = e.pointerType;
  if (isTouchPointer(e.pointerType)) decodeHold.setFingerDown(true);
});
const endListTouch = (e) => {
  // Released a moment later, so a flush cannot change the row under the finger before its click lands.
  if (isTouchPointer(e.pointerType)) setTimeout(() => decodeHold.setFingerDown(false), 100);
};
decodesPanelEl?.addEventListener('pointerup', endListTouch);
decodesPanelEl?.addEventListener('pointercancel', endListTouch);

// Capture phase on the tbody: for a touch, a tap on a row opens its sheet and NOTHING is sent (today a
// tap on a responder row transmits at once); only a sheet button acts. A mouse passes through untouched.
decodesBody.addEventListener('click', (ev) => {
  if (sheetDispatching || !isTouchPointer(lastListPointerType)) return;
  ev.stopPropagation();
  ev.preventDefault();
  const tr = /** @type {HTMLElement} */ (ev.target)?.closest?.('tr');
  const r  = /** @type {any} */ (tr)?.__decode;
  if (!tr || !r || isUnconfirmedRow(r)) return;   // FR-181: no sheet, so no Answer or Select
  const sheetClass = classifyDecodeRow(r.message, decodeRowContext());
  const actions = rowSheetActions(sheetClass, houndModeKind({ houndActive: currentTxRole === 'hound', clickStarted: currentHoundClickStarted }));
  if (actions.length === 0) return;   // a row with no action gets no sheet
  openTouchSheet({
    title: sheetClass.fox ? 'Fox' : 'Decode', detail: r.message,
    buttons: actions.map((a) => ({
      label: a.label,
      run: () => {
        sheetDispatching = true;
        try {
          // The same handlers the desktop uses: Answer = the double-click engage, Select = the click.
          tr.dispatchEvent(new MouseEvent(a.id === 'answer' ? 'dblclick' : 'click', { bubbles: true, cancelable: true }));
        } finally { sheetDispatching = false; }
      },
    })),
    onOpen: () => decodeHold.setSheetOpen(true),
    onClose: () => decodeHold.setSheetOpen(false),
  });
}, true);
// A browser may still synthesise a double-click from a touch double-tap: it must not engage.
decodesBody.addEventListener('dblclick', (ev) => {
  if (sheetDispatching || !isTouchPointer(lastListPointerType)) return;
  ev.stopPropagation();
  ev.preventDefault();
}, true);

/** @type {(() => void)|null} */
let closeCurrentSheet = null;

/**
 * A bottom sheet (touch only): a title, a detail line, one button per action and Cancel. Only a button
 * acts; the backdrop and Cancel just close it.
 * @param {{title: string, detail: string, buttons: Array<{label: string, run: () => void}>,
 *          onOpen?: () => void, onClose?: () => void}} opts
 */
function openTouchSheet(opts) {
  closeCurrentSheet?.();
  const backdrop = document.createElement('div');
  backdrop.className = 'touch-sheet-backdrop';
  const sheet = document.createElement('div');
  sheet.className = 'touch-sheet';
  sheet.setAttribute('role', 'dialog');
  sheet.setAttribute('aria-modal', 'true');
  sheet.setAttribute('aria-label', opts.title);
  const title = document.createElement('div');
  title.className = 'touch-sheet-title';
  title.textContent = opts.title;
  const detail = document.createElement('div');
  detail.className = 'touch-sheet-detail';
  detail.textContent = opts.detail;   // textContent: an FT8 free-text message may contain markup characters
  sheet.append(title, detail);

  const close = () => {
    backdrop.remove();
    sheet.remove();
    if (closeCurrentSheet === close) closeCurrentSheet = null;
    opts.onClose?.();
  };
  closeCurrentSheet = close;
  for (const b of [...opts.buttons, { label: 'Cancel', run: () => {} }]) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.textContent = b.label;
    btn.addEventListener('click', () => { close(); b.run(); });
    sheet.append(btn);
  }
  // The tap that opened a sheet is followed by a compatibility click on the new backdrop: ignore it.
  const openedAt = performance.now();
  backdrop.addEventListener('click', () => {
    if (backdropShouldClose(openedAt, performance.now())) close();
  });
  document.body.append(backdrop, sheet);
  opts.onOpen?.();
  /** @type {HTMLElement|null} */ (sheet.querySelector('button'))?.focus();
}

/** localStorage, or null when blocked (private mode, disabled storage). */
const phoneStorage = (() => { try { return window.localStorage; } catch { return null; } })();

let txRowsMoved = false;

/** The three TX message rows are information on a phone: they move into the transcript section. */
function setTxRowsInTranscript(inTranscript) {
  const rows = [1, 2, 3].map((n) => document.getElementById(`tx-msg-${n}`)).filter(Boolean);
  if (rows.length !== 3) return;
  if (inTranscript && !txRowsMoved) {
    document.getElementById('tx-transcript-section')?.prepend(...rows);
    txRowsMoved = true;
  } else if (!inTranscript && txRowsMoved) {
    document.querySelector('.tx-state-row')?.after(...rows);
    txRowsMoved = false;
  }
}

/** Creates (once) a collapsible bar, puts it before `before` (it moves on rotation) and returns its toggle button. */
function ensurePhoneBar(id, label, before) {
  let bar = document.getElementById(id);
  if (!bar) {
    bar = document.createElement('div');
    bar.id = id;
    bar.className = 'phone-bar';
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.dataset.label = label;
    bar.append(btn);
  }
  if (before && bar.nextElementSibling !== before) before.before(bar);
  return /** @type {HTMLButtonElement} */ (bar.querySelector('button'));
}

function setBarState(btn, collapsed) {
  btn.setAttribute('aria-expanded', String(!collapsed));
  btn.textContent = `${btn.dataset.label} ${collapsed ? '\u25B8' : '\u25BE'}`;
}

/**
 * The height of the fixed QSO bar, for the portrait page's bottom padding (design D4): it changes
 * when the buttons wrap or the pile-up row appears. Phone layouts only.
 */
function syncPhoneBarHeight() {
  const app = document.getElementById('app');
  const bar = document.getElementById('tx-controls-section');
  if (!app || !bar) return;
  if (phoneLayout(window.matchMedia.bind(window))) app.style.setProperty('--phone-bar-height', `${bar.offsetHeight}px`);
  else app.style.removeProperty('--phone-bar-height');
}

if (window.ResizeObserver) {
  const bar = document.getElementById('tx-controls-section');
  if (bar) new ResizeObserver(syncPhoneBarHeight).observe(bar, { box: 'border-box' });
}

/** Applies (or removes) the phone layout's page structure; called at load and when a query changes. */
function applyPhoneLayout() {
  const layout = phoneLayout(window.matchMedia.bind(window));
  const app = document.getElementById('app');
  const txPanel = document.getElementById('tx-panel');
  if (!app || !txPanel) return;
  syncPhoneBarHeight();

  if (!layout) {
    document.getElementById('waterfall-bar')?.remove();
    document.getElementById('transcript-bar')?.remove();
    app.classList.remove('waterfall-collapsed');
    txPanel.classList.remove('transcript-collapsed');
    setTxRowsInTranscript(false);
    return;
  }

  setTxRowsInTranscript(true);

  const wfBtn = ensurePhoneBar('waterfall-bar', 'Waterfall', document.querySelector(waterfallToggleAnchor(layout)));
  const wfCollapsed = readCollapsed(phoneStorage, WATERFALL_COLLAPSED_KEY, defaultWaterfallCollapsed(layout));
  app.classList.toggle('waterfall-collapsed', wfCollapsed);
  setBarState(wfBtn, wfCollapsed);
  wfBtn.onclick = () => {
    const next = !app.classList.contains('waterfall-collapsed');
    app.classList.toggle('waterfall-collapsed', next);
    setBarState(wfBtn, next);
    writeCollapsed(phoneStorage, WATERFALL_COLLAPSED_KEY, next);
    window.dispatchEvent(new Event('resize'));   // the canvas sizes itself when it becomes visible
  };

  const trBtn = ensurePhoneBar('transcript-bar', 'Transcript and messages', document.getElementById('tx-transcript-section'));
  const trCollapsed = readCollapsed(phoneStorage, TRANSCRIPT_COLLAPSED_KEY, defaultTranscriptCollapsed());
  txPanel.classList.toggle('transcript-collapsed', trCollapsed);
  setBarState(trBtn, trCollapsed);
  trBtn.onclick = () => {
    const next = !txPanel.classList.contains('transcript-collapsed');
    txPanel.classList.toggle('transcript-collapsed', next);
    setBarState(trBtn, next);
    writeCollapsed(phoneStorage, TRANSCRIPT_COLLAPSED_KEY, next);
  };
}

for (const q of [PORTRAIT_QUERY, LANDSCAPE_QUERY]) {
  try { window.matchMedia(q).addEventListener('change', applyPhoneLayout); } catch { /* old browser: layout at load only */ }
}
if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', applyPhoneLayout);
else applyPhoneLayout();

// ── Hound mode (FR-154, FR-155, FR-161, FR-162) ──────────────────────────

const houndModeEl      = /** @type {HTMLInputElement|null} */ (document.getElementById('hound-mode'));
const houndModeRowEl   = document.getElementById('hound-mode-row');
const houndNoticeEl    = document.getElementById('hound-notice');
const houndNoticeLine2 = document.getElementById('hound-notice-line2');

/** The Hound switch row, the notice and its second line, from the mode, how it started and the stored setting (houndMode.js). */
function updateHoundUi() {
  const houndActive = currentTxRole === 'hound';
  const ui = houndUiState({ houndActive, showHoundSwitch: houndSwitchSetting, clickStarted: currentHoundClickStarted });
  if (houndModeEl)      houndModeEl.checked = houndActive;
  if (houndModeRowEl)   houndModeRowEl.hidden = !ui.rowShown;
  if (houndNoticeEl)    houndNoticeEl.hidden = !ui.noticeShown;
  if (houndNoticeLine2) houndNoticeLine2.textContent = ui.secondLine;
}

/** Takes `houndClickStarted` from a TX status when it carries one (the daemon omits it where it cannot say). @param {any} status */
function noteHoundClickStarted(status) {
  if (typeof status?.houndClickStarted === 'boolean') currentHoundClickStarted = status.houndClickStarted;
}
const houndRefusalEl = document.getElementById('hound-refusal');

/** @param {string|null} reason  the daemon's refusal code, or null to clear the line */
function showHoundRefusal(reason) {
  if (!houndRefusalEl) return;
  houndRefusalEl.textContent = reason ? houndRefusalText(reason) : '';
  houndRefusalEl.hidden      = !reason;
}

houndModeEl?.addEventListener('change', async () => {
  houndModeEl.disabled = true;
  showHoundRefusal(null);
  try {
    const status = await postTxHoundMode(houndModeEl.checked);
    noteHoundClickStarted(status);
    renderTxPanel(
      status.state             ?? 'Idle',
      status.partner           ?? null,
      status.autoAnswerEnabled ?? false,
      status.role              ?? currentTxRole,
      status.keying            ?? false,
      status.lastTxMessage     ?? null);
  } catch (err) {
    console.error('POST /api/v1/tx/hound-mode failed:', err);
    houndModeEl.checked = currentTxRole === 'hound';
  } finally {
    houndModeEl.disabled = false;
  }
});

// ── Resend last (issue #314, FR-125) ─────────────────────────────────────

const txResendBtnEl = /** @type {HTMLButtonElement|null} */ (document.getElementById('tx-resend-btn'));

const RESEND_REASONS = {
  'tx-disabled': 'Enable TX first',
  transmitting: 'Not while transmitting',
  'nothing-to-resend': 'Nothing to resend right now',
};

function updateResendButton() {
  if (!txResendBtnEl) return;
  const s = resendButtonState({
    autoAnswerEnabled: currentAutoAnswerEnabled, keying: currentKeying, state: currentTxState,
    lastTxMessage: currentLastTxMessage, lastCompletedAtMs, nowMs: Date.now(), armedForMs: resendArmedForMs,
    role: currentTxRole,
  });
  txResendBtnEl.disabled    = !s.enabled;
  txResendBtnEl.textContent = s.label;
  txResendBtnEl.title       = s.title;
}

/** FR-132: a row reply replaces an armed Resend last on the daemon, so the button must stop announcing it. */
function clearArmedResend() {
  resendArmedForMs = null;
  updateResendButton();
}

txResendBtnEl?.addEventListener('click', async () => {
  txResendBtnEl.disabled = true;
  try {
    const res = await postTxResendLast();
    if (res.ok) {
      resendArmedForMs = Date.parse(res.body?.armedForUtc ?? '') || null;
    } else {
      txResendBtnEl.title = RESEND_REASONS[res.body?.reason] ?? `Refused (${res.status})`;
    }
  } catch (err) {
    console.error('POST /api/v1/tx/resend-last failed:', err);
  }
  updateResendButton();
});

/**
 * FR-160, FR-163: marks a Fox row with text as well as colour: a "Fox" badge in the message cell, a "worked" badge when the Fox is
 * already in the log on this band, the tooltip, and a pointer cursor where a double-click will call the Fox. The message text itself
 * stays one text node, so copying the cell still copies the message.
 * @param {HTMLTableRowElement} tr @param {HTMLTableCellElement} cell @param {any} r
 * @param {ReturnType<typeof classifyDecodeRow>} cls
 */
function decorateFoxRow(tr, cell, r, cls) {
  const badge = document.createElement('span');
  badge.className = 'fox-badge';
  badge.textContent = 'Fox';
  const badges = [badge];
  if (showWorkedTag(cls, r.workedBefore)) {
    const worked = document.createElement('span');
    worked.className = 'fox-worked-badge';
    worked.textContent = 'worked';
    worked.title = WORKED_TAG_TITLE;
    badges.push(worked);
  }
  cell.prepend(...badges);
  tr.title = foxRowTitle(cls);
  if (cls.foxCallable) tr.style.cursor = 'pointer';
}

/**
 * FR-181: marks an unconfirmed row with text as well as colour. No handler is attached to such a row, so neither a click nor a double-click starts anything.
 * @param {HTMLTableRowElement} tr @param {HTMLTableCellElement} cell
 */
function decorateUnconfirmedRow(tr, cell) {
  const badge = document.createElement('span');
  badge.className = 'unconfirmed-badge';
  badge.textContent = UNCONFIRMED_TAG;
  cell.prepend(badge);
  tr.classList.add('decode-unconfirmed');
  tr.title = UNCONFIRMED_TITLE;
}

function handleDecodes(results) {
  if (!results || results.length === 0) return;

  // Remove placeholder row on first real decode.
  const placeholder = decodesBody.querySelector('tr .td-no-data, tr td.td-no-data');
  if (placeholder) placeholder.closest('tr')?.remove();

  // Prepend newest rows (results are newest first if multiple in one cycle).
  for (const r of results) {
    const dtStr  = (r.dt >= 0 ? '+' : '') + r.dt.toFixed(1);
    const snrStr = r.snr >= 0 ? `+${r.snr}` : `${r.snr}`;

    // Use textContent for each cell — FT8 Type 5 (free-text) messages may contain
    // characters that are valid HTML (<, >, &, ") and must not be parsed as markup.
    const tr = document.createElement('tr');
    tr.appendChild(makeCell(r.time));
    tr.appendChild(makeCell(r.band ?? ''));
    tr.appendChild(makeCell(snrStr));
    tr.appendChild(makeCell(dtStr));
    tr.appendChild(makeCell(String(r.freqHz)));
    const messageCell = makeCell(r.message);   // FR-160: a Fox row gets its badges below, once the row is classified
    tr.appendChild(messageCell);
    tr.appendChild(makeCell(formatRegion(r.region)));

    // Worked-before Ctc/DXCC/Cnt/CQz/ITz columns (qso-confirmation /
    // qso-confirmation-band-awareness capabilities). Default to empty (never worked before, or
    // unresolved) when the field or a given sub-field is absent.
    const wb = r.workedBefore;
    tr.appendChild(makeWorkedBeforeCell(wb?.contact));
    tr.appendChild(makeWorkedBeforeCell(wb?.country));
    tr.appendChild(makeWorkedBeforeCell(wb?.continent));
    tr.appendChild(makeWorkedBeforeCell(wb?.cqZone));
    tr.appendChild(makeWorkedBeforeCell(wb?.ituZone));

    // decode-panel-filtering: track distinct attribute values seen this session (for the
    // column-header popup's checkbox candidates), retain the raw decode on the row (so
    // reapplyDecodeFilterToRenderedRows can re-evaluate it later without a server round-trip),
    // and hide the row now if it fails the currently active filter.
    if (r.region) {
      if (r.region.entity)          seenEntities.add(r.region.entity);
      if (r.region.continent)       seenContinents.add(r.region.continent);
      if (r.region.cqZone != null)  seenCqZones.add(r.region.cqZone);
      if (r.region.ituZone != null) seenItuZones.add(r.region.ituZone);
    }
    // qso-transcript-panel (FR-062): capture a received-message transcript entry for any
    // decode belonging to the operator's own tracked conversation, sourced from the raw
    // decode feed *before* decode-panel-filtering/decode-noise-suppression gating is applied,
    // and independent of currentDecodeFilter (design.md Decisions 1 and 3).
    if (shouldCaptureDecode(r.message, txCallsign, currentTxPartner)) {
      appendTranscriptEntry('received', r.message, currentTxPartner);
    }

    /** @type {any} */ (tr).__decode = r;
    tr.hidden = !isRowVisible(r, currentDecodeFilter, callsignFilterText, txCallsign);

    // Store cycle-start UTC string as a data attribute for the dblclick handler.
    tr.dataset.cqCycleStartUtc = parseFt8CycleStartUtc(r.time);

    // CQ row highlighting (TX-D01). The double-click-to-answer gesture itself is handled
    // exclusively by the D-CALLER-012 engage-decode listener below (D-CALLER-019 removed the
    // redundant legacy postTxAnswerCq dblclick handler that used to live here — it always lost
    // the race against engage-decode's own abort-then-dispatch and produced a guaranteed
    // spurious 409 on every double-click; see
    // dev-tasks/2026-07-12-answerer-abort-hard-stop-and-reengage-timing.md).
    // The highlight classes come from decodeRowClasses.js,.
    // Highlight any row addressed to the operator's callsign in red (any token matches our callsign).
    const rowClass = classifyDecodeRow(r.message, decodeRowContext());
    // FR-181: an unconfirmed row is shown, marked, and nothing else: no highlight that invites a click, no cursor, no click or double-click handler.
    if (isUnconfirmedRow(r)) {
      decorateUnconfirmedRow(tr, messageCell);
      decodesBody.prepend(tr);
      continue;
    }
    applyDecodeRowClasses(tr, rowClass);
    if (rowClass.cq) tr.style.cursor = 'pointer';
    if (rowClass.fox) decorateFoxRow(tr, messageCell, r, rowClass);   // FR-160, FR-163
    const msgTokens = r.message.split(' ');

    // Task 7.5 / 7.7 — Caller responder highlighting and click-to-select.
    // When role is 'caller', state is WaitAnswer, and CallerPartnerSelect is
    // 'None', highlight rows where someone is calling us back (first token ===
    // txCallsign or its base callsign, to handle /P suffix stripping by the
    // FT8 decoder) and attach a click handler that fires
    // POST /api/v1/tx/select-responder with the responder's callsign.
    // Note: decode-responder (teal) wins over decode-partner (red) in the CSS
    // cascade when both apply, correctly signalling that the row is clickable.
    if (rowClass.responder) {
      tr.style.cursor = 'pointer';

      let selectInFlight = false;
      tr.addEventListener('click', async () => {
        if (selectInFlight) return;
        selectInFlight = true;
        tr.style.pointerEvents = 'none';

        const responderCallsign    = msgTokens[1];
        const responseCycleStartUtc = tr.dataset.cqCycleStartUtc;
        try {
          const status = await postTxSelectResponder(
            responderCallsign, r.freqHz, responseCycleStartUtc);
          clearArmedResend();
          renderTxPanel(
            status.state             ?? currentTxState,
            status.partner           ?? currentTxPartner,
            status.autoAnswerEnabled ?? currentAutoAnswerEnabled,
            status.role              ?? currentTxRole,
            status.keying            ?? currentKeying,
            status.lastTxMessage     ?? null);
          setTimeout(() => {
            selectInFlight = false;
            tr.style.pointerEvents = '';
          }, 400);
        } catch (err) {
          selectInFlight = false;
          tr.style.pointerEvents = '';
          const errStatus = /** @type {any} */ (err)?.status;
          if (errStatus === 409 || errStatus === 405) {
            console.warn('postTxSelectResponder ignored — role/state mismatch:', errStatus);
          } else {
            console.error('postTxSelectResponder error:', err);
          }
        }
      });
    }

    // ── D-CALLER-012: Double-click any decode row to abort + engage ───────────
    // The first click of a double-click fires the existing single-click handlers
    // (CQ answer or responder select) which fail gracefully with 409 if not idle.
    // The dblclick then calls engage-decode which performs the abort + re-engage
    // atomically on the server.
    let engageInFlight = false;
    tr.addEventListener('dblclick', async (event) => {
      event.preventDefault();                          // best-effort: browsers don't reliably
                                                          // treat text selection as dblclick's
                                                          // preventable default action
      // D-CALLER-019: this listener is now the only dblclick handler on CQ rows (the redundant
      // legacy postTxAnswerCq handler was removed above). Carry forward its stray-selection
      // cleanup so double-clicking still doesn't leave a "CQ " text selection behind — see the
      // history this cleanup used to live under, above the removed block.
      window.getSelection()?.removeAllRanges();
      if (engageInFlight) return;

      // FR-160/FR-161: a Fox row that cannot be called (its hash is unresolved, or it is the Fox signing us off) does nothing
      // unless Hound mode was ticked by hand (FR-155: then any decode may name the Fox, and the daemon says why it cannot).
      const houndKind = houndModeKind({ houndActive: currentTxRole === 'hound', clickStarted: currentHoundClickStarted });
      if (rowClass.fox && !rowClass.foxCallable && houndKind !== 'manual') return;
      // A callable Fox row picked while Hound mode is off starts Hound mode and the engagement in one step (the daemon decides).
      const houndPick = rowClass.fox && rowClass.foxCallable && houndKind === 'off';
      engageInFlight = true;
      showHoundRefusal(null);

      try {
        let status;
        try {
          status = await postTxEngageDecode(
            r.message,
            r.freqHz,
            tr.dataset.cqCycleStartUtc,
            /* confirm */ false,
            r.snr,
            houndPick);
        } catch (err) {
          const code = /** @type {any} */ (err)?.status;

          // engagement-target-validation: soft block — ask the operator to confirm before
          // retrying with confirm:true. A cancelled prompt leaves the QSO aborted-but-idle,
          // exactly like the 422 "not actionable" case below.
          if (code === 409 && /** @type {any} */ (err)?.requiresConfirmation) {
            const reason = /** @type {any} */ (err)?.reason || 'This callsign looks implausible.';
            const proceed = window.confirm(confirmDialogText(reason));
            if (!proceed) {
              console.info('D-CALLER-012: engagement rejected, operator declined to override:', r.message);
              try {
                const s = await getTxStatus();
                renderTxPanel(s.state, s.partner, s.autoAnswerEnabled, s.role, s.keying, s.lastTxMessage);
              } catch { /* ignore secondary error */ }
              return;
            }

            // The retry carries houndPick too: without it a confirmed click-start would arrive as a plain pick and be refused.
            status = await postTxEngageDecode(
              r.message,
              r.freqHz,
              tr.dataset.cqCycleStartUtc,
              /* confirm */ true,
              r.snr,
              houndPick);
          } else {
            throw err;
          }
        }

        showHoundRefusal(null);
        noteHoundClickStarted(status);
        renderTxPanel(
          status.state             ?? 'Idle',
          status.partner           ?? null,
          status.autoAnswerEnabled ?? false,
          status.role              ?? currentTxRole,
          status.keying            ?? false,
          status.lastTxMessage     ?? null);

      } catch (err) {
        const code = /** @type {any} */ (err)?.status;

        if (code === 409 && /** @type {any} */ (err)?.houndRefusal) {
          showHoundRefusal(/** @type {any} */ (err).houndRefusal);   // FR-155: the reason is shown

        } else if (code === 422) {
          // Message not actionable (73, or not addressed to us) — abort already
          // happened.  Refresh state from the server so the UI reflects Idle.
          console.info('D-CALLER-012: engage-decode not actionable for:', r.message);
          try {
            const s = await getTxStatus();
            renderTxPanel(s.state, s.partner, s.autoAnswerEnabled, s.role, s.keying, s.lastTxMessage);
          } catch { /* ignore secondary error */ }

        } else if (code === 503) {
          console.warn('D-CALLER-012: engage-decode — abort timed out (503).');

        } else {
          console.error('D-CALLER-012: engage-decode error:', err);
        }

      } finally {
        clearArmedResend();   // engage-decode aborts first on the server, which cancels an armed resend
        engageInFlight = false;
        // FR-130: a refused engage may have left it armed, and the notice for the click may already have been read.
        refreshConfigDerivedState();
      }
    });
    // ── End D-CALLER-012 ─────────────────────────────────────────────────────

    decodesBody.prepend(tr);
  }

  // Cap at MAX_DECODE_ROWS — remove excess from the bottom.
  const rows = decodesBody.querySelectorAll('tr');
  for (let i = MAX_DECODE_ROWS; i < rows.length; i++) {
    rows[i].remove();
  }
}

// ── Cycle countdown timer (FR-018) ────────────────────────────────────────

/** Duration of one FT8 cycle in seconds. */
const CYCLE_DURATION_S = 15;

/**
 * Window in seconds after the cycle boundary during which audio playback
 * started will still produce a decodable FT8 cycle.
 *
 * An FT8 transmission occupies 12.64 s (79 symbols × 0.16 s/symbol).
 * Within a 15 s cycle the latest usable start is 15 − 12.64 = 2.36 s.
 * Empirically, decode quality degrades noticeably beyond ~2 s, so the GO
 * window is set conservatively at 2 s to keep the indicator honest.
 */
const GO_WINDOW_S = 2;

const cycleTimerEl   = /** @type {HTMLElement} */ (document.getElementById('cycle-timer'));
const cycleDisplayEl = /** @type {HTMLElement} */ (document.getElementById('cycle-display'));

/**
 * Update the cycle display element with the current phase.
 *
 * Phases:
 *   posInCycle < GO_WINDOW_S  → "GO" (green) — good time to start a test recording
 *   posInCycle >= GO_WINDOW_S → "X.Xs" countdown to the next cycle boundary
 */
function tickCycleTimer() {
  const posInCycle = (Date.now() / 1000) % CYCLE_DURATION_S;
  if (posInCycle < GO_WINDOW_S) {
    cycleDisplayEl.textContent = 'GO';
    cycleDisplayEl.className   = 'cycle-go';
  } else {
    const remaining = CYCLE_DURATION_S - posInCycle;
    cycleDisplayEl.textContent = remaining.toFixed(1) + 's';
    cycleDisplayEl.className   = 'cycle-counting';
  }
}

/**
 * The 100 ms countdown interval, started at most once however often the configuration is
 * applied (#212, FR-087: the configuration is re-applied every time the Settings panel closes).
 */
const cycleTimer = createCycleTimer({ tick: tickCycleTimer });

// ── Config-derived state (#212, FR-087) ───────────────────────────────────
//
// The main page reads its configuration-derived state from the daemon, and no WebSocket event
// reports a configuration change. Each read below therefore has an idempotent `apply…` half, so
// the same code serves the first load (`initConfigDerivedState`) and every later refresh
// (`refreshConfigDerivedState`, on Settings close and on a WebSocket reconnect). Design E1 lists
// every load-time read and why it is, or is not, refreshed.

/**
 * Apply `GET /api/v1/config` to the page: countdown visibility, the operator's callsign and grid
 * (and the message rows built from them) and the pile-up selection mode. Idempotent.
 * @param {any} config
 */
function applyConfig(config) {
  applyRadioButton(config.cat);
  // FR-036: the hidden attribute is never used; CSS provides the default (visibility: hidden).
  const visible = cycleTimer.apply(!!config.showCycleCountdown);
  cycleTimerEl.style.visibility = visible ? 'visible' : '';

  // Task 6.8: extract callsign and grid from tx config; refresh message rows.
  if (config.tx?.callsign) { txCallsign = config.tx.callsign; if (callsignFilterText !== '') reapplyDecodeFilterToRenderedRows(); }   // FR-165: the own-call exception follows the callsign
  if (config.tx?.grid)     txGrid     = config.tx.grid;
  houndSwitchSetting = config.tx?.showHoundSwitch === true;   // FR-162
  updateHoundUi();
  // Task 7.6: read callerPartnerSelect for decode-responder row click handling.
  // Guard against null/undefined (not falsy) so 'First' (which is truthy anyway)
  // and 'None' are both accepted, and any future integer serialisation artefacts
  // are still captured correctly.
  if (config.tx?.callerPartnerSelect != null) {
    currentCallerPartnerSelect = config.tx.callerPartnerSelect;
  }
  // Sync checkbox state (no event fired).
  if (pileupAutoSelectEl) {
    pileupAutoSelectEl.checked = (currentCallerPartnerSelect === 'First');
  }
  renderMessageRows(currentTxPartner, currentTxState, currentAutoAnswerEnabled, currentTxRole);
}

/**
 * Apply the working-frequency list: cache the active protocol's entries and rebuild the dial
 * dropdown if it is showing. Idempotent.
 * @param {Array<{protocol: string, frequencyMHz: number, description: string}>} entries
 */
function applyFrequencies(entries) {
  if (!Array.isArray(entries)) return;
  cachedFt8Frequencies = entries.filter(e => e.protocol === activeProtocol);

  // F-004: if the dropdown was already rendered before the fetch resolved (start-up race —
  // WebSocket status arrives before the HTTP round-trip completes), force a rebuild now so all
  // frequency options appear. It also picks up an edited list after Settings (#212).
  const existing = document.getElementById('dial-freq');
  if (existing?.tagName === 'SELECT') {
    unlessDialFocused(() => {
      const currentVal = parseFloat(/** @type {HTMLSelectElement} */ (existing).value);
      renderDialFreqSelect(isFinite(currentVal) ? currentVal : 0);
    });
  }
}

/** Reads the state again once the operator leaves a control that a change had to skip. */
function readAfterBlur() {
  refreshConfigDerivedState();
}

/**
 * Applies a change to the dial control, but never under the operator's hand (FR-130): while it has the
 * focus the change waits until it loses it.
 * @param {() => void} apply
 */
function unlessDialFocused(apply) {
  const dial = document.getElementById('dial-freq');
  if (dial?.tagName === 'SELECT' && dial === document.activeElement) {
    dial.addEventListener('blur', readAfterBlur, { once: true });   // the same listener is added once only
  } else {
    apply();
  }
}

/** FR-134: says so while transmitting is switched off. Engage, CQ and Resend stay clickable: the daemon refuses. */
function setTransmitAllowed(allowed) {
  const notice = document.getElementById('tx-off-notice');
  if (notice) notice.hidden = allowed !== false;
}

/** The daemon's current CAT failure sentence (FR-136), for the page line and the transcript. */
let currentCatReason = null;

/**
 * FR-136: why CAT last failed (or that the radio may still be transmitting), and FR-135: the note
 * while the radio is keyed without confirmation.
 */
function setCatNotices(reason, pttNote) {
  currentCatReason = reason ?? null;
  const reasonEl = document.getElementById('cat-reason');
  if (reasonEl) {
    reasonEl.textContent = currentCatReason ?? '';
    reasonEl.hidden = !currentCatReason;
  }
  const noteEl = document.getElementById('tx-ptt-note');
  if (noteEl) {
    noteEl.textContent = pttNote ?? '';
    noteEl.hidden = !pttNote;
  }
}

/**
 * Apply `GET /api/v1/status`: device, decode button, dial and CAT badge. Idempotent.
 * @param {any} status
 */
function applyDaemonStatus(status) {
  setTransmitAllowed(status.transmitAllowed);
  setCatNotices(status.catReason, status.catPttNote);
  setAudioDeviceName(status.audioDevice ?? '(no device)');
  setDecodingState(status.decodingEnabled ?? true, !!status.audioDevice);
  // With CAT connected the cat_status frames drive the dial and the badge; this answer may be older than they are.
  if (status.catConnectionStatus !== 'Connected') {
    unlessDialFocused(() => updateDialFreq(status.catConnectionStatus, status.dialFrequencyMHz));
    setCatStatus(status.catConnectionStatus);
  }
}

/**
 * Apply `GET /api/v1/tx/status` to the TX panel. Idempotent.
 * @param {any} status
 */
function applyTxStatus(status) {
  // FR-PILEUP-001: initialise pileup mode from the status response if present.
  if (status.callerPartnerSelect != null) {
    currentCallerPartnerSelect = status.callerPartnerSelect;
  }
  // FR-130: an armed Resend last shows, and goes, on every page.
  resendArmedForMs = Date.parse(status.resendArmedForUtc ?? '') || null;
  noteHoundClickStarted(status);   // FR-161
  renderTxPanel(
    status.state             ?? 'Idle',
    status.partner           ?? null,
    status.autoAnswerEnabled ?? false,
    status.role              ?? 'answerer',
    status.keying            ?? false,
    status.lastTxMessage     ?? null);
}

/**
 * Apply the daemon's decode-filter state and re-evaluate every rendered row. Idempotent.
 * @param {any} state
 */
function applyDecodeFilter(state) {
  filterEpoch.bump();
  currentDecodeFilter = { ...UNFILTERED_DECODE_FILTER, ...state };
  reapplyDecodeFilterToRenderedRows();
}

/**
 * Re-read the shared state and apply each source on its own: one failing GET leaves the others applied
 * (and the page keeps what it already showed for the failed one). A source that changed while its GET
 * was out is not applied; it is read again (FR-130). Nothing here writes to the daemon.
 * @returns {Promise<void>}
 */
const readConfigDerivedState = createCoalescer(async () => {
  const again = () => { readConfigDerivedState(); };
  await Promise.all([
    getConfig().then(applyConfig).catch(err =>
      console.warn('GET /api/v1/config failed — config-derived state unchanged:', err)),
    getFrequencies().then(applyFrequencies).catch(() => {
      // Best-effort; the dropdown keeps what it had (or falls back to its single-option display).
    }),
    applyIfCurrent(statusEpoch, getStatus, applyDaemonStatus, again).catch(err =>
      console.warn('GET /api/v1/status failed:', err)),
    applyIfCurrent(txEpoch, getTxStatus, applyTxStatus, again).catch(err =>
      // Non-fatal — the TX panel keeps its state.
      console.warn('GET /api/v1/tx/status failed:', err)),
    applyIfCurrent(filterEpoch, getDecodeFilter, applyDecodeFilter, again).catch(err =>
      console.warn('GET /api/v1/decode-filter failed — filter state unchanged:', err)),
  ]);
});

/** One-time start-up read (from DOMContentLoaded). */
function initConfigDerivedState() {
  // Remove the HTML hidden attribute unconditionally — CSS provides the default
  // visibility: hidden state.  This prevents a FOUC if the attribute is left on
  // the element at parse time.
  cycleTimerEl.removeAttribute('hidden');
  return readConfigDerivedState();
}

/**
 * Re-read the config-derived state without reloading the page: called when the daemon reports a change
 * (FR-130), when the Settings panel closes and when the WebSocket reconnects after a disconnect (a daemon restart can finish after
 * the panel has closed, so the close-time reads may have seen the old daemon or failed).
 */
function refreshConfigDerivedState() {
  return readConfigDerivedState();
}

// ── Status bar elements ───────────────────────────────────────────────────

const wsStateEl        = /** @type {HTMLElement} */ (document.getElementById('ws-state'));
const audioDeviceEl    = /** @type {HTMLElement} */ (document.getElementById('audio-device'));
const audioIndicatorEl = /** @type {HTMLElement} */ (document.getElementById('audio-indicator'));
const decodeToggleEl   = /** @type {HTMLButtonElement} */ (/** @type {unknown} */ (document.getElementById('decode-toggle')));
const catBadgeEl       = /** @type {HTMLElement} */ (document.getElementById('cat-badge'));

/** Shows the audio device name; the tooltip carries it in full, for when the header cuts it (D7). */
function setAudioDeviceName(name) {
  audioDeviceEl.textContent = name;
  audioDeviceEl.title = `Active audio device: ${name}`;
}

function setWsState(state, label) {
  wsStateEl.className = state;
  wsStateEl.textContent = label;
}

// ── Dial frequency rendering (FR-044) ────────────────────────────────────

/**
 * Replace #dial-freq with a plain <span> showing the formatted frequency.
 * Used when CAT is disabled, in error, or not yet connected.
 * @param {number|null|undefined} freqMHz
 */
function renderDialFreqSpan(freqMHz) {
  const hz  = typeof freqMHz === 'number' ? freqMHz : 0;
  const old = document.getElementById('dial-freq');
  if (!old) return;

  // If it's already a span, just update the text.
  if (old.tagName === 'SPAN') {
    old.textContent = hz.toFixed(3) + ' MHz';
    return;
  }

  const span = document.createElement('span');
  span.id          = 'dial-freq';
  span.title       = 'Effective dial frequency (CAT live value or configured value)';
  span.textContent = hz.toFixed(3) + ' MHz';
  old.replaceWith(span);
}

/**
 * Display text of one dial-dropdown option.
 * @param {{frequencyMHz: number, description: string}} entry
 * @returns {string}
 */
function dialOptionText(entry) {
  return entry.frequencyMHz.toFixed(3) + ' MHz'
         + (entry.description ? ` — ${entry.description}` : '');
}

/**
 * Whether `select` already shows exactly the cached frequency list: same length and the same
 * (value, text) pair at every position.
 * @param {HTMLSelectElement} select
 * @returns {boolean}
 */
function dialSelectShowsCachedList(select) {
  if (select.options.length !== cachedFt8Frequencies.length) return false;
  return cachedFt8Frequencies.every((entry, i) =>
    select.options[i].value === String(entry.frequencyMHz) &&
    select.options[i].textContent === dialOptionText(entry));
}

/**
 * Replace #dial-freq with a <select> populated from the cached FT8 frequency
 * list. Selects the option closest to freqMHz. Attaches a change handler
 * that calls POST /api/v1/tune and updates the display on success.
 * @param {number|null|undefined} freqMHz
 */
function renderDialFreqSelect(freqMHz) {
  const hz  = typeof freqMHz === 'number' ? freqMHz : 0;
  const old = document.getElementById('dial-freq');
  if (!old) return;

  // Re-use the existing select only if it already shows exactly the cached list. The comparison
  // is on CONTENT (value and text of every option), not on the option count: a start-up race
  // (F-004) leaves fewer options than the cache, and an edit in Settings can keep the count while
  // changing a description or a frequency (#212).
  if (old.tagName === 'SELECT' &&
      cachedFt8Frequencies.length > 0 &&
      dialSelectShowsCachedList(/** @type {HTMLSelectElement} */ (old))) {
    updateSelectValue(/** @type {HTMLSelectElement} */ (old), hz);
    return;
  }

  const select = document.createElement('select');
  select.id    = 'dial-freq';
  select.title = 'Select working frequency (CAT will tune the rig)';

  if (cachedFt8Frequencies.length === 0) {
    const opt = document.createElement('option');
    opt.textContent = hz.toFixed(3) + ' MHz';
    opt.value       = String(hz);
    select.appendChild(opt);
  } else {
    for (const entry of cachedFt8Frequencies) {
      const opt = document.createElement('option');
      opt.value       = String(entry.frequencyMHz);
      opt.textContent = dialOptionText(entry);
      select.appendChild(opt);
    }
  }

  updateSelectValue(select, hz);

  select.addEventListener('change', async () => {
    const chosen = parseFloat(select.value);
    if (!isFinite(chosen)) return;
    try {
      const result = await postTune(chosen);
      // Update the display to the confirmed effective frequency.
      renderDialFreqSelect(result.effectiveFrequencyMHz);
    } catch (err) {
      console.error('POST /api/v1/tune failed:', err);
    }
  });

  old.replaceWith(select);
}

/**
 * Select the option whose value is closest to freqMHz.
 * @param {HTMLSelectElement} select
 * @param {number}            freqMHz
 */
function updateSelectValue(select, freqMHz) {
  let best = null;
  let bestDiff = Infinity;
  for (const opt of select.options) {
    const diff = Math.abs(parseFloat(opt.value) - freqMHz);
    if (diff < bestDiff) {
      bestDiff = diff;
      best     = opt;
    }
  }
  if (best) select.value = best.value;
}

/**
 * Update the CAT connection badge (FR-033).
 * Status is 'Connected', 'Connecting', 'Error', 'Disabled', or absent.
 * @param {string|null|undefined} status
 */
function setCatStatus(status) {
  if (!status || status === 'Disabled') {
    catBadgeEl.hidden     = true;
    catBadgeEl.textContent = '';
    catBadgeEl.className   = '';
    return;
  }
  catBadgeEl.hidden     = false;
  catBadgeEl.textContent = 'CAT';
  catBadgeEl.title       = 'CAT rig connection state: ' + status;
  catBadgeEl.className   = 'cat-badge cat-' + status.toLowerCase();
}

/**
 * Update the audio activity indicator (FR-020).
 * @param {boolean} active
 */
function setAudioActive(active) {
  audioIndicatorEl.className = active ? 'audio-active' : 'audio-inactive';
  audioIndicatorEl.title = active
    ? 'Audio active — signal above noise floor detected in the last 5 seconds'
    : 'Audio inactive — no signal above noise floor in the last 5 seconds';
}

// ── Level and mains-hum read-out (NOISE-HUM, FR-187) ───────────────────────
const noiseReadoutEl = /** @type {HTMLElement} */ (document.getElementById('noise-readout'));
const noiseLevelEl   = /** @type {HTMLElement} */ (document.getElementById('noise-level'));
const noiseHumEl     = /** @type {HTMLElement} */ (document.getElementById('noise-hum'));
const noiseLevelLine = /** @type {SVGElement}   */ (document.querySelector('#noise-level-trend polyline'));
const noiseHumLine   = /** @type {SVGElement}   */ (document.querySelector('#noise-hum-trend polyline'));

/** The last hour of rows, oldest first: the daemon's history, then each `noise` event. */
let noiseHistory = [];

/** Draws the read-out from `noiseHistory` and the clock. The alert is the daemon's flag; nothing is computed here. */
function renderNoiseReadout() {
  const view = describeReadout(noiseHistory, Date.now());
  noiseLevelEl.textContent = view.levelText;
  noiseHumEl.textContent   = view.humText;
  noiseLevelLine.setAttribute('points', view.levelPoints);
  noiseHumLine.setAttribute('points', view.humPoints);
  noiseReadoutEl.classList.toggle('noise-alert', view.alert);
  noiseReadoutEl.title = view.title;
}

/** Reads the daemon's history (a connect or a reload) and draws it. A failure leaves the dashes. */
function loadNoiseHistory() {
  getNoiseHistory()
    .then((rows) => { noiseHistory = normaliseHistory(rows); renderNoiseReadout(); })
    .catch(() => { /* no history: the next noise event starts the line */ });
}

// A reading goes back to dashes when capture stops delivering rows (checked every few seconds, not per event).
setInterval(renderNoiseReadout, 5000);

/**
 * Update the merged decode status/toggle control to reflect the current pipeline state (FR-017).
 * @param {boolean} enabled  - Whether decoding is active.
 * @param {boolean} hasDevice - Whether an audio device is configured.
 */
function setDecodingState(enabled, hasDevice) {
  statusEpoch.bump();
  decodingEnabled = enabled;

  if (!hasDevice) {
    decodeToggleEl.textContent = 'No device';
    decodeToggleEl.className   = '';
    decodeToggleEl.disabled    = true;
    return;
  }

  if (enabled) {
    decodeToggleEl.textContent = 'DECODING';
    decodeToggleEl.className   = 'decoding-active';
    decodeToggleEl.disabled    = false;
  } else {
    decodeToggleEl.textContent = 'Start decoding';
    decodeToggleEl.className   = 'decoding-stopped';
    decodeToggleEl.disabled    = false;
  }
}

/**
 * Dispatch dial-freq rendering based on CAT connection status (FR-044).
 * @param {string|null|undefined} catStatus
 * @param {number|null|undefined} freqMHz
 */
/** Latest rig reading from the cat_status event (issue #252); read-only display. */
let lastRigWatts = null;

/**
 * Show the rig's RF power and mode next to the dial, hidden when both are unknown.
 * @param {number|null|undefined} watts
 * @param {string|null|undefined} mode
 */
function updateRigReadout(watts, mode) {
  lastRigWatts = typeof watts === 'number' ? watts : null;
  const el = document.getElementById('rig-readout');
  if (!el) return;
  const parts = [];
  if (typeof watts === 'number') parts.push(Math.round(watts) + ' W');
  if (mode) parts.push(mode);
  el.textContent = parts.join(' ');
  el.hidden = parts.length === 0;
}

function updateDialFreq(catStatus, freqMHz) {
  if (catStatus === 'Connected' || catStatus === 'Connecting') {
    renderDialFreqSelect(freqMHz);
  } else {
    renderDialFreqSpan(freqMHz);
  }
}

// ── QSO Log Confirmation Dialog (qso-log-dialog) ─────────────────────────

/**
 * Format an ISO 8601 UTC date-time string for display.
 * @param {string} isoStr
 * @returns {string}
 */
function fmtUtc(isoStr) {
  try {
    return new Date(isoStr).toISOString().replace('T', ' ').replace(/\.\d+Z$/, 'Z');
  } catch {
    return isoStr;
  }
}

/** The log dialog that is open or being opened, and how to close it without sending anything. */
let shownLogDialog = null;
/** The last `qsoLogged` notice, for a dialog still loading when it arrived. */
let lastLoggedQso = null;

/** FR-130: closes the log dialog of a QSO that has been logged. */
function onQsoLogged(logged) {
  lastLoggedQso = logged;
  if (isSameQso(shownLogDialog?.ev, logged)) shownLogDialog.close();
}

/**
 * Open the QSO confirmation dialog with data from the daemon's `qsoReview` WS event.
 * Guards against double-open; suppresses Escape close (cancel button only).
 * @param {object} ev  The parsed `qsoReview` WebSocket event object.
 */
async function openQsoLogDialog(ev) {
  const dialog = /** @type {HTMLDialogElement|null} */ (
    document.getElementById('qso-log-dialog'));
  if (!dialog) return;

  // Guard: if already open, warn and ignore.
  if (dialog.open) {
    console.warn('[qso-log-dialog] Dialog already open — ignoring duplicate qsoReview event.');
    return;
  }

  const dupNotice = document.getElementById('dlg-duplicate');
  if (dupNotice) dupNotice.hidden = true;   // issue #313: a fresh dialog starts without the duplicate question

  // Suppress Escape key close (cancel button is the only way to dismiss).
  const cancelHandler = (/** @type {Event} */ e) => e.preventDefault();
  dialog.addEventListener('cancel', cancelHandler, { once: false });

  shownLogDialog = {
    ev,
    close: () => {
      dialog.removeEventListener('cancel', cancelHandler);
      if (dialog.open) dialog.close();
    },
  };

  // Fresh duplicate-question buttons: a listener left from an earlier QSO must never save that QSO again.
  for (const id of ['dlg-dup-save', 'dlg-dup-cancel']) {
    const old = document.getElementById(id);
    old?.replaceWith(old.cloneNode(true));
  }

  // Populate read-only summary fields.
  const set = (id, val) => {
    const el = document.getElementById(id);
    if (el) el.textContent = val ?? '';
  };
  set('dlg-callsign', ev.callsign);
  set('dlg-grid',     ev.grid ?? '—');
  set('dlg-mode',     'FT8');
  set('dlg-freq',     ev.freqMHz != null ? ev.freqMHz.toFixed(6) : '');
  set('dlg-rst-sent', ev.rstSent);
  set('dlg-rst-rcvd', ev.rstRcvd);
  set('dlg-start',    fmtUtc(ev.startUtc));
  set('dlg-end',      fmtUtc(ev.endUtc));
  set('dlg-operator', ev.operatorCallsign ?? '');

  // Pre-fill editable fields from retained values.
  const txPowerEl      = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-tx-power'));
  const commentEl      = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-comment'));
  const propModeEl     = /** @type {HTMLSelectElement|null} */ (document.getElementById('dlg-prop-mode'));
  const nameEl         = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-name'));
  const exchSentEl     = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-exch-sent'));
  const exchRcvdEl     = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-exch-rcvd'));
  const retainTxPEl    = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-retain-tx-power'));
  const retainCommentEl = /** @type {HTMLInputElement|null} */ (document.getElementById('dlg-retain-comment'));
  const retainPropMEl  = /** @type {HTMLInputElement|null}  */ (document.getElementById('dlg-retain-prop-mode'));

  if (txPowerEl)     txPowerEl.value = ev.retainedTxPower ?? '';
  // Issue #252: show the rig's reading beside the field; never overwrites what is typed.
  const rigHintEl = document.getElementById('dlg-rig-power-hint');
  if (rigHintEl) {
    rigHintEl.textContent = lastRigWatts !== null ? `rig: ${Math.round(lastRigWatts)} W` : '';
    rigHintEl.hidden = lastRigWatts === null;
  }
  if (commentEl)     commentEl.value = ev.retainedComment ?? '';
  if (nameEl)        nameEl.value    = '';
  if (exchSentEl)    exchSentEl.value = '';
  if (exchRcvdEl)    exchRcvdEl.value = '';

  // Populate Prop Mode dropdown from /api/v1/prop-modes.
  if (propModeEl) {
    propModeEl.innerHTML = '';
    try {
      const modes = await getPropModes();
      // Filter to the active protocol only (OBS-003: removed dead `|| m.protocol === ''` branch).
      const ft8Modes = Array.isArray(modes)
        ? modes.filter(m => m.protocol === activeProtocol)
        : [];
      for (const m of ft8Modes) {
        const opt = document.createElement('option');
        opt.value       = m.value;
        opt.textContent = m.description ? `${m.value ? m.value + ' — ' : ''}${m.description}` : m.value;
        propModeEl.appendChild(opt);
      }
    } catch (err) {
      console.warn('[qso-log-dialog] Failed to load prop modes:', err);
      // OBS-001: API unavailable — restore the hardcoded blank fallback so the select
      // is never empty and the operator can still submit the dialog.
      const fallback = document.createElement('option');
      fallback.value = '';
      fallback.textContent = 'Not specified';
      propModeEl.appendChild(fallback);
    }
    // Pre-select retained prop mode.
    const retainedPm = ev.retainedPropMode ?? '';
    if ([...propModeEl.options].some(o => o.value === retainedPm)) {
      propModeEl.value = retainedPm;
    } else if (propModeEl.options.length > 0) {
      propModeEl.selectedIndex = 0;
    }
  }

  // Wire Cancel button (once; remove previous listener to avoid stacking).
  const cancelBtn = document.getElementById('dlg-cancel-btn');
  const logBtn    = document.getElementById('dlg-log-qso-btn');

  const handleCancel = () => {
    dialog.removeEventListener('cancel', cancelHandler);
    dialog.close();
  };

  const handleLog = async () => {
    logBtn && (logBtn.disabled = true);
    try {
      const body = {
        callsign:         ev.callsign,
        grid:             ev.grid     ?? null,
        rstSent:          ev.rstSent,
        rstRcvd:          ev.rstRcvd,
        startUtc:         ev.startUtc,
        endUtc:           ev.endUtc,
        freqMHz:          ev.freqMHz,
        operatorCallsign: ev.operatorCallsign,
        name:             nameEl?.value.trim()    || null,
        txPower:          txPowerEl?.value.trim() || null,
        comment:          commentEl?.value.trim() || null,
        propMode:         propModeEl?.value        || null,
        exchSent:         exchSentEl?.value.trim() || null,
        exchRcvd:         exchRcvdEl?.value.trim() || null,
        retainTxPower:    retainTxPEl?.checked  ?? false,
        retainComment:    retainCommentEl?.checked ?? false,
        retainPropMode:   retainPropMEl?.checked ?? false,
      };
      const res = await postLogQsoRaw(body);
      if (res.status === 409 && res.body?.reason === 'duplicate') {
        // Issue #313: already logged. Ask; "Save anyway" resends with confirmDuplicate, Cancel closes.
        const notice = document.getElementById('dlg-duplicate');
        const text   = document.getElementById('dlg-duplicate-text');
        if (notice && text) {
          text.textContent = duplicateDialogText(res.body.loggedAtUtc);
          notice.hidden = false;
          document.getElementById('dlg-dup-save')?.addEventListener('click', async () => {
            const again = await postLogQsoRaw({ ...body, confirmDuplicate: true });
            if (again.ok) { dialog.removeEventListener('cancel', cancelHandler); dialog.close(); }
          }, { once: true });
          document.getElementById('dlg-dup-cancel')?.addEventListener('click', () => {
            dialog.removeEventListener('cancel', cancelHandler);
            dialog.close();
          }, { once: true });
          return;
        }
      }
      if (!res.ok) throw new Error(`HTTP ${res.status}`);
      dialog.removeEventListener('cancel', cancelHandler);
      dialog.close();
    } catch (err) {
      console.error('[qso-log-dialog] POST /api/v1/tx/log-qso failed:', err);
      logBtn && (logBtn.disabled = false);
      // Leave dialog open so the operator can retry.
    }
  };

  // Attach one-time handlers; cloneNode trick avoids listener accumulation.
  if (cancelBtn) {
    const freshCancel = cancelBtn.cloneNode(true);
    cancelBtn.parentNode?.replaceChild(freshCancel, cancelBtn);
    freshCancel.addEventListener('click', handleCancel, { once: true });
  }
  if (logBtn) {
    const freshLog = logBtn.cloneNode(true);
    logBtn.parentNode?.replaceChild(freshLog, logBtn);
    freshLog.disabled = false;
    freshLog.addEventListener('click', handleLog, { once: true });
  }

  if (isSameQso(ev, lastLoggedQso)) {   // logged on another screen while the prop modes were loading
    dialog.removeEventListener('cancel', cancelHandler);
    return;
  }
  dialog.showModal();
}

// ── Initialise ────────────────────────────────────────────────────────────

document.addEventListener('DOMContentLoaded', () => {

  // decode-panel-filtering: wire column-header popups (the filter state itself is read below).
  initDecodeFilter();

  // Seed everything the daemon owns on first load: config (callsign, grid, countdown, pile-up
  // mode; task 6.8), the working-frequency list (task 8.1), the TX panel (tasks 6.1 / 7.4) and the
  // decode filter. The same reads run again on every Settings close and WebSocket reconnect.
  initConfigDerivedState();

  // Task 6.6 — Enable TX / TX Armed toggle button.
  if (txEnableBtnEl) {
    txEnableBtnEl.addEventListener('click', async () => {
      txEnableBtnEl.disabled = true;
      try {
        const status = currentAutoAnswerEnabled
          ? await postTxDisable()
          : await postTxEnable();
        renderTxPanel(
          status.state             ?? currentTxState,
          status.partner           ?? currentTxPartner,
          status.autoAnswerEnabled ?? false,
          undefined,
          status.keying            ?? false,
          status.lastTxMessage     ?? null);
      } catch (err) {
        console.error('TX enable/disable failed:', err);
      } finally {
        txEnableBtnEl.disabled = false;
      }
    });
  }

  // Task 6.7 — Abort TX button. D-TX-UI-001: read response body and re-render
  // so the button returns to disarmed state immediately after abort.
  if (txAbortBtnEl) {
    txAbortBtnEl.addEventListener('click', async () => {
      txAbortBtnEl.disabled = true;
      showHoundRefusal(null);
      try {
        const status = await postTxAbort();
        renderTxPanel(
          status.state             ?? currentTxState,
          status.partner           ?? null,
          status.autoAnswerEnabled ?? false,
          undefined,
          status.keying            ?? false,
          status.lastTxMessage     ?? null);
      } catch (err) {
        console.error('POST /api/v1/tx/abort failed:', err);
      } finally {
        txAbortBtnEl.disabled = false;
      }
    });
  }

  // Task 11.8 / 3.9 — Call CQ / Stop CQ toggle button.
  // When role === 'caller' && state !== 'Idle': engaged session — POST /api/v1/tx/stop-cq
  //   requests a graceful stop (any in-progress TX plays out; no immediate audio kill).
  //   Does NOT re-render the panel from this response directly (web-frontend spec) — the
  //   panel updates once the subsequent txState WS event with state: 'Idle' arrives,
  //   consistent with how Abort TX is already handled.
  // Otherwise (Idle, any role): POST /api/v1/tx/call-cq starts a new CQ session (existing).
  // Uses a 400 ms inFlight guard on the call-cq path to block double-clicks, same pattern
  // as CQ-row clicks. The stop-cq path has no such guard — the spec requires it to be
  // idempotent on the backend, so a second click while the first is in flight is harmless.
  if (txCallCqBtnEl) {
    let callCqInFlight = false;
    txCallCqBtnEl.addEventListener('click', async () => {

      // ── Graceful stop path ────────────────────────────────────────────
      if (currentTxRole === 'caller' && currentTxState !== 'Idle') {
        try {
          await postTxStopCq();
          // Intentionally no renderTxPanel call here — see comment above.
        } catch (err) {
          console.error('POST /api/v1/tx/stop-cq failed:', err);
        }
        return;
      }

      // ── Normal Call CQ path ───────────────────────────────────────────
      if (callCqInFlight) return;
      callCqInFlight = true;
      txCallCqBtnEl.disabled = true;
      try {
        const status = await postTxCallCq();
        renderTxPanel(
          status.state             ?? currentTxState,
          status.partner           ?? currentTxPartner,
          status.autoAnswerEnabled ?? true,
          status.role              ?? 'caller',
          status.keying            ?? false,
          status.lastTxMessage     ?? null);
        setTimeout(() => {
          callCqInFlight = false;
          // Button re-enable / label driven by renderTxPanel (via WS events).
        }, 400);
      } catch (err) {
        callCqInFlight = false;
        txCallCqBtnEl.disabled = (currentTxRole !== 'caller') && (currentTxState !== 'Idle');
        if (/** @type {any} */ (err)?.status === 409) {
          console.warn('Call CQ rejected — TX busy.');
        } else {
          console.error('POST /api/v1/tx/call-cq failed:', err);
        }
      }
    });
  }

  // FR-PILEUP-001 — Pileup-mode toggle change handler (register once at DOMContentLoaded).
  if (pileupAutoSelectEl) {
    pileupAutoSelectEl.addEventListener('change', async () => {
      const newMode = pileupAutoSelectEl.checked ? 'First' : 'None';
      // Optimistic local update.
      currentCallerPartnerSelect = newMode;

      try {
        await postTxCallerPartnerSelect(newMode);
      } catch (err) {
        // Revert on error.
        currentCallerPartnerSelect = newMode === 'First' ? 'None' : 'First';
        pileupAutoSelectEl.checked = (currentCallerPartnerSelect === 'First');
        console.error('Failed to save pileup mode:', err);
      }
    });
  }

  // Live waterfall renderer — replaces the static placeholder.
  const canvas   = /** @type {HTMLCanvasElement} */ (document.getElementById('waterfall'));
  const renderer = new WaterfallRenderer(canvas);
  // FR-145: a palette applied or previewed also repaints the canvas colours and the waterfall table.
  window.addEventListener(PALETTE_EVENT, () => renderer.refreshPalette());

  // FR-086: ResizeObserver can fire many times per frame during a window drag; repaint at most once
  // per animation frame. A change of devicePixelRatio (monitor change, browser zoom) changes the
  // physical size without changing the CSS size, so it feeds the same path.
  let waterfallResizeFramePending = false;
  function scheduleWaterfallResize() {
    if (waterfallResizeFramePending) return;
    waterfallResizeFramePending = true;
    requestAnimationFrame(() => {
      waterfallResizeFramePending = false;
      renderer.resize();
      refreshWaterfallScaleTitles();
    });
  }
  const observer = new ResizeObserver(scheduleWaterfallResize);
  observer.observe(canvas.parentElement ?? canvas);

  // FR-110: time scale (lines per pixel row), kept in this browser's localStorage. Every access is
  // guarded (a private window or blocked storage must not break the page); invalid or missing = 1.
  const waterfallScaleEl = /** @type {HTMLSelectElement} */ (document.getElementById('waterfall-scale'));
  const getWaterfallStorage = () => window.localStorage;

  /** Hover text of each choice: how much history it shows at the current canvas height. */
  function refreshWaterfallScaleTitles() {
    const rows = renderer.rows;
    for (const opt of waterfallScaleEl.options) {
      const k = normaliseLinesPerRow(opt.value);
      opt.title = rows > 0 ? `×${k}: about ${historySpanText(rows, k)} of history` : '';
    }
    waterfallScaleEl.title = waterfallScaleEl.selectedOptions[0]?.title ?? '';
  }

  const initialScale = readStoredLinesPerRow(getWaterfallStorage);
  renderer.setLinesPerRow(initialScale);
  waterfallScaleEl.value = String(initialScale);
  refreshWaterfallScaleTitles();
  waterfallScaleEl.addEventListener('change', () => {
    const k = normaliseLinesPerRow(waterfallScaleEl.value);
    renderer.setLinesPerRow(k);
    writeStoredLinesPerRow(getWaterfallStorage, k);
    refreshWaterfallScaleTitles();
  });

  /** Re-arms a one-shot listener for the NEXT devicePixelRatio change. */
  function watchDevicePixelRatio() {
    const query = window.matchMedia(`(resolution: ${window.devicePixelRatio}dppx)`);
    query.addEventListener('change', () => {
      scheduleWaterfallResize();
      watchDevicePixelRatio();
    }, { once: true });
  }
  watchDevicePixelRatio();

  // ── Audio offset / cursor state ───────────────────────────────────────────

  const rxFreqDisplayEl = /** @type {HTMLElement} */ (document.getElementById('rx-freq-display'));
  const txFreqDisplayEl = /** @type {HTMLElement} */ (document.getElementById('tx-freq-display'));
  const holdTxFreqEl    = /** @type {HTMLInputElement} */ (/** @type {unknown} */ (document.getElementById('hold-tx-freq')));

  /** Current RX cursor position in Hz. Mirrored locally to avoid DOM reads on every click. */
  let currentRxHz = 1500;
  /** Current TX cursor position in Hz. */
  let currentTxHz = 1500;

  /**
   * Apply an audio offset update to all local UI elements.
   * Called on WS events and after local cursor interactions.
   * @param {number}  rxHz
   * @param {number}  txHz
   * @param {boolean} holdTxFreq
   */
  function applyAudioOffset(rxHz, txHz, holdTxFreq) {
    currentRxHz = rxHz;
    currentTxHz = txHz;
    renderer.setRxHz(rxHz);
    renderer.setTxHz(txHz);
    if (rxFreqDisplayEl) rxFreqDisplayEl.textContent = rxHz + ' Hz';
    if (txFreqDisplayEl) txFreqDisplayEl.textContent = txHz + ' Hz';
    if (holdTxFreqEl)    holdTxFreqEl.checked = holdTxFreq;
  }

  /**
   * Fire-and-forget POST /api/v1/audio-offset.
   * Logs errors to console; never throws so cursor updates always succeed locally.
   * @param {number}  rxHz
   * @param {number}  txHz
   * @param {boolean} holdTxFreq
   */
  async function postAudioOffsetSilently(rxHz, txHz, holdTxFreq) {
    try {
      await postAudioOffset(rxHz, txHz, holdTxFreq);
    } catch (err) {
      console.error('POST /api/v1/audio-offset failed:', err);
    }
  }

  /**
   * Task 6.1 / D5 — Map a canvas mouse event to an audio frequency in Hz.
   * Uses offsetX (CSS pixels, DPR-independent) divided by the CSS width of the
   * canvas element, then scaled to MAX_FREQ_HZ (3000 Hz).
   * @param {MouseEvent} e
   * @returns {number}  Hz, clamped to [0, 3000].
   */
  function freqFromEvent(e) {
    const rect = canvas.getBoundingClientRect();
    const hz   = Math.round((e.offsetX / rect.width) * 3000);
    return Math.max(0, Math.min(3000, hz));
  }

  // Task 4.1 (f-004-operator-visibility-improvements, waterfall-cursors) —
  // Ctrl+left-click: RX. Shift+left-click: both RX and TX. Any left-click with no
  // modifier held is a no-op — this is the whole point of the change (design.md
  // Decision 3): existing plain-click muscle memory stops working, on purpose, so an
  // accidental click during a live session can no longer silently retune anything.
  canvas.addEventListener('click', (e) => {
    if (e.shiftKey) {
      // Shift+left-click: set both RX and TX to the same frequency.
      const hz = freqFromEvent(e);
      applyAudioOffset(hz, hz, holdTxFreqEl?.checked ?? false);
      postAudioOffsetSilently(hz, hz, holdTxFreqEl?.checked ?? false);
    } else if (e.ctrlKey) {
      // Ctrl+left-click: set RX only; TX stays unchanged.
      const hz = freqFromEvent(e);
      applyAudioOffset(hz, currentTxHz, holdTxFreqEl?.checked ?? false);
      postAudioOffsetSilently(hz, currentTxHz, holdTxFreqEl?.checked ?? false);
    }
    // No modifier held: no-op — deliberately does not touch RX/TX or call the API.
  });

  // Task 4.2 — Ctrl+right-click: set TX. Shift+right-click and an unmodified
  // right-click are no-ops. The browser's context menu is suppressed unconditionally
  // for every right-click regardless of modifier (design.md Decision 3) — the waterfall
  // canvas has no useful native context-menu items, and showing it only for the
  // no-op cases would be an inconsistent experience tied to a modifier key the
  // operator may not even be thinking about.
  canvas.addEventListener('contextmenu', (e) => {
    e.preventDefault();
    if (!e.ctrlKey) return; // Shift+right-click or unmodified right-click: no-op.
    const hz = freqFromEvent(e);
    applyAudioOffset(currentRxHz, hz, holdTxFreqEl?.checked ?? false);
    postAudioOffsetSilently(currentRxHz, hz, holdTxFreqEl?.checked ?? false);
  });

  // Issue #309 (M4): a TOUCH tap on the waterfall (under 10 px, under 500 ms) opens a sheet showing the
  // tapped frequency; only a sheet button retunes, through the same functions as the desktop modifier
  // clicks, honouring Hold TX Freq. A drag or a long press does nothing, so scrolling cannot retune, and
  // a mouse click stays the deliberate no-op above.
  /** @type {{x: number, y: number, t: number}|null} */
  let waterfallDown = null;
  canvas.addEventListener('pointerdown', (e) => {
    waterfallDown = isTouchPointer(e.pointerType) ? { x: e.clientX, y: e.clientY, t: performance.now() } : null;
  });
  canvas.addEventListener('pointercancel', () => { waterfallDown = null; });
  canvas.addEventListener('pointerup', (e) => {
    const down = waterfallDown;
    waterfallDown = null;
    if (!down || !isTap({ pointerType: e.pointerType, dx: e.clientX - down.x, dy: e.clientY - down.y, ms: performance.now() - down.t })) return;
    const rect = canvas.getBoundingClientRect();
    const hz = tapToHz(e.clientX - rect.left, rect.width);
    openTouchSheet({
      title: `${hz} Hz`, detail: 'Tapped audio frequency',
      buttons: waterfallSheetActions(hz, currentRxHz, currentTxHz, holdTxFreqEl?.checked ?? false).map((a) => ({
        label: a.label,
        run: () => {
          applyAudioOffset(a.rxHz, a.txHz, a.holdTxFreq);
          postAudioOffsetSilently(a.rxHz, a.txHz, a.holdTxFreq);
        },
      })),
    });
  });

  // Task 7.3 — Hold TX Freq checkbox change handler.
  if (holdTxFreqEl) {
    holdTxFreqEl.addEventListener('change', () => {
      postAudioOffsetSilently(currentRxHz, currentTxHz, holdTxFreqEl.checked);
    });
  }

  // W2: requestAnimationFrame throttle state for spectrum rendering.
  // Coalesces rapid onmessage deliveries into at most one putImageData call per
  // browser frame, preventing the JS main thread from being starved by putImageData.
  let pendingSpectrumBins = null;
  let spectrumRafPending  = false;

  // Decode toggle button — calls /api/v1/decode/start or /decode/stop (FR-017).
  decodeToggleEl.addEventListener('click', async () => {
    const endpoint = decodingEnabled ? '/api/v1/decode/stop' : '/api/v1/decode/start';
    decodeToggleEl.disabled = true;
    try {
      const key = getApiKey();
      const response = await fetch(endpoint, {
        method:  'POST',
        headers: key ? { 'X-Api-Key': key } : {},
      });
      if (response.status === 401) {
        redirectToLogin();
        return;
      }
      if (response.ok) {
        const data = await response.json();
        setDecodingState(data.decodingEnabled ?? decodingEnabled, !!data.audioDevice);
      } else {
        // Re-enable button on error so the operator can retry.
        decodeToggleEl.disabled = false;
        console.error(`${endpoint} returned HTTP ${response.status}`);
      }
    } catch (err) {
      decodeToggleEl.disabled = false;
      console.error(`${endpoint} network error:`, err);
    }
  });

  // Connect WebSocket and update status bar.
  // wasDisconnected: the next `connected` is a RECONNECT (not the first connect, which
  // initConfigDerivedState() covers). The hub sends only `status` on connect, so after a daemon
  // restart the config-derived state is re-read here (FR-087).
  let wasDisconnected = false;
  connect((event) => {
    if (event.type === '__state') {
      if (event.payload === 'connected') {
        setWsState('connected', 'Connected');
        loadNoiseHistory();
        if (wasDisconnected) {
          wasDisconnected = false;
          refreshConfigDerivedState();
        }
      } else {
        wasDisconnected = true;
        setWsState('disconnected', 'Disconnected');
        setAudioDeviceName('(no device)');
        setAudioActive(false);
        setCatStatus(null);
      }
      return;
    }

    if (event.type === 'status' && event.payload) {
      setTransmitAllowed(event.payload.transmitAllowed);
      setCatNotices(event.payload.catReason, event.payload.catPttNote);
      const { audioDevice, audioActive } = event.payload;
      setAudioDeviceName(audioDevice ?? '(no device)');
      setAudioActive(audioActive ?? false);
      setDecodingState(event.payload.decodingEnabled ?? true, !!audioDevice);
      // FR-032 / FR-044: status event carries effective dial frequency and CAT status.
      unlessDialFocused(() => updateDialFreq(event.payload.catConnectionStatus, event.payload.dialFrequencyMHz));
      setCatStatus(event.payload.catConnectionStatus);
      // Task 7.4 — initialise cursor state from the status event so newly-connected
      // tabs immediately show the correct cursor positions without waiting for a change.
      applyAudioOffset(
        event.payload.rxAudioOffsetHz ?? 1500,
        event.payload.txAudioOffsetHz ?? 1500,
        event.payload.holdTxFreq      ?? false);
      return;
    }

    // FR-130: something one screen can change has changed; the notice carries nothing, so read it.
    if (event.type === 'stateChanged') {
      refreshConfigDerivedState();
      return;
    }

    // FR-144 (A12.1): the palette in use, or which one is in use, changed (perhaps on another screen). The
    // notice carries no colours: this page and the windows it holds (Settings, Radio) fetch the CSS again;
    // each one repaints its canvases and rebuilds the waterfall table on the event that applying raises.
    if (event.type === 'paletteChanged') {
      const frames = Array.from(document.querySelectorAll('dialog iframe'))
        .map((frame) => frame.contentWindow)
        .filter(Boolean);
      applyEverywhere([window, ...frames], getApiKey());
      return;
    }

    // FR-130: a QSO was logged (perhaps on another screen): its log dialog here is done with.
    if (event.type === 'qsoLogged') {
      onQsoLogged(event);
      return;
    }

    // NOISE-HUM (FR-187): one row per measured window.
    if (event.type === 'noise' && event.payload) {
      noiseHistory = pushRow(noiseHistory, event.payload);
      renderNoiseReadout();
      return;
    }

    if (event.type === 'heartbeat' && event.payload) {
      // Update audio activity indicator from the heartbeat window (FR-020).
      setAudioActive(event.payload.audioActive ?? false);
      return;
    }

    if (event.type === 'spectrum' && Array.isArray(event.payload)) {
      // W2: store latest bins; schedule a single render on the next animation frame.
      // If another frame is already pending, just update the pending data — the already-
      // scheduled rAF callback will pick up the latest value when it fires.
      pendingSpectrumBins = event.payload;
      if (!spectrumRafPending) {
        spectrumRafPending = true;
        requestAnimationFrame(() => {
          spectrumRafPending = false;
          if (pendingSpectrumBins !== null) {
            renderer.render(pendingSpectrumBins);
            pendingSpectrumBins = null;
          }
        });
      }
      return;
    }

    // FR-033 / FR-044: cat_status event updates frequency display and CAT indicator.
    if (event.type === 'cat_status' && event.payload) {
      updateDialFreq(event.payload.status, event.payload.dialFrequencyMHz);
      updateRigReadout(event.payload.rigRfPowerWatts, event.payload.rigMode);
      setCatStatus(event.payload.status);
      setCatNotices(event.payload.reason, event.payload.pttNote);
      return;
    }

    // Task 6.4 — audioOffset event: update cursors, readouts, and checkbox.
    // Pushed by the daemon when the operator changes settings from another tab
    // or when the QSO answerer auto-updates the TX cursor (Hold TX = OFF).
    if (event.type === 'audioOffset' && event.payload) {
      applyAudioOffset(
        event.payload.rxHz,
        event.payload.txHz,
        event.payload.holdTxFreq);
      return;
    }

    // Task 6.5 / 7.4 — txState event: update TX panel state and message rows.
    // D-TX-UI-003: read autoAnswerEnabled from the event (now carried in the WS frame)
    // so QSO completion / abort disarms the panel without a separate HTTP call.
    // Task 7.1: role field updates currentTxRole for decode-table highlighting.
    if (event.type === 'txState') {
      renderTxPanel(
        event.state             ?? 'Idle',
        event.partner           ?? null,
        event.autoAnswerEnabled ?? currentAutoAnswerEnabled,
        event.role              ?? undefined,
        event.keying            ?? currentKeying,
        event.lastTxMessage     ?? null);

      // qso-transcript-panel (FR-062): append an abort entry, folded inline into the unified
      // transcript, when the daemon reports an abort reason (superseding the prior FR-UX-002
      // abort-only log this section replaced).
      if (event.abortReason) {
        appendTranscriptEntry('abort', describeAbortReason(event.abortReason, currentCatReason), event.partner ?? null);
      }
      return;
    }

    if (event.type === 'decode') {
      offerDecodes(event.payload);
      return;
    }

    // Issue #313: RR73 was sent again to a just-completed partner; one transcript line, no separator.
    if (event.type === 'qsoResent') {
      appendTranscriptEntry('event', resentTranscriptText(event.logged === true), event.partner ?? null);
      lastCompletedAtMs = Date.now();
      updateResendButton();
      return;
    }

    // decode-panel-filtering: another client (or this one's own POST) changed the daemon's
    // filter state — re-evaluate every already-rendered row and refresh an open popup so the
    // change is reflected immediately, without a page reload.
    if (event.type === 'decodeFilterChanged' && event.payload) {
      filterEpoch.bump();
      currentDecodeFilter = { ...UNFILTERED_DECODE_FILTER, ...event.payload };
      reapplyDecodeFilterToRenderedRows();
      refreshOpenFilterPopupIfAny();
      return;
    }

    // qso-log-dialog (tasks 11.1–11.2): open the QSO confirmation dialog.
    if (event.type === 'qsoReview') {
      openQsoLogDialog(event);
      return;
    }
  });

  // D-LAN-005: update the Settings nav link to carry the API key so the browser
  // navigation does not trigger an unnecessary auth challenge.
  // getApiKey() is already imported from './api.js'; bootstrapApiKeyFromUrl() has
  // already run at module load time (before DOMContentLoaded), so the key is present.
  const settingsNavLink = document.querySelector('nav a[href="/settings.html"]');
  if (settingsNavLink) {
    const key = getApiKey();
    if (key) {
      settingsNavLink.href = '/settings.html?key=' + encodeURIComponent(key);
    }
    initSettingsPanel(/** @type {HTMLAnchorElement} */ (settingsNavLink));
  }

  // FR-134: the "switched off" notice opens Settings on the tab that holds the switch.
  const txOffLink = /** @type {HTMLAnchorElement|null} */ (document.getElementById('tx-off-link'));
  if (txOffLink && settingsNavLink) {
    txOffLink.href = settingsNavLink.getAttribute('href') ?? '/settings.html';
    txOffLink.addEventListener('click', (ev) => {
      if (ev.button !== 0 || ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.altKey) return;
      ev.preventDefault();
      sessionStorage.setItem('settings-tab', 'tab-radio');   // settings.js restores this tab
      settingsNavLink.click();
    });
  }

  // Issue #252 step 2: the Radio window opens through the very same panel code as Settings.
  const radioLink = /** @type {HTMLAnchorElement|null} */ (document.getElementById('radio-link'));
  if (radioLink) {
    const key = getApiKey();
    if (key) radioLink.dataset.href = '/radio.html?key=' + encodeURIComponent(key);
    initEmbeddedPanel({
      link: radioLink, dialogId: 'radio-dialog', bodyId: 'radio-dialog-body', closeId: 'radio-dialog-close',
      title: 'Radio', closeMessage: RADIO_CLOSE_MESSAGE,
    });
  }
});

/** `postMessage` type the embedded Radio page sends to ask the main page to close the window. */
const RADIO_CLOSE_MESSAGE = 'owsfz.radio.close';

/**
 * Enables or disables the Radio link from the `cat` block of the configuration: enabled only with
 * CAT enabled and the RigCtld link, otherwise disabled with a tooltip naming the reason. A disabled
 * link has no href, so a middle click or "open in new tab" cannot reach the page either.
 * Re-evaluated at page load and after Settings closes (through `refreshConfigDerivedState`).
 * @param {{enabled?: boolean, rigModel?: string}|null|undefined} cat
 */
function applyRadioButton(cat) {
  const link = document.getElementById('radio-link');
  if (!link) return;
  const state = radioButtonState(cat);
  link.setAttribute('aria-disabled', String(!state.enabled));
  link.classList.toggle('disabled', !state.enabled);
  link.title = state.enabled ? 'Open the radio controls' : state.reason;
  if (state.enabled) link.setAttribute('href', link.dataset.href ?? '/radio.html');
  else link.removeAttribute('href');
}

// ── Settings panel (#212, FR-087) ─────────────────────────────────────────

/** `postMessage` type the embedded Settings page sends to ask the main page to close the panel. */
const SETTINGS_CLOSE_MESSAGE = 'owsfz.settings.close';

/**
 * Wires the Settings link, the panel's own close button and the dialog's cancel event to the ONE
 * close function, and makes a plain left-click open Settings in a modal iframe instead of
 * navigating (the page behind keeps running). Anything but an unmodified primary-button click
 * falls through to the link's real href.
 *
 * Close paths, all through `requestCloseSettings()`:
 *   1. the Close link inside the iframe        (postMessage from settings.js)
 *   2. the panel's close button
 *   3. Escape with focus inside the iframe     (postMessage from settings.js)
 *   4. Escape on the main page                 (the dialog's `cancel` event)
 *
 * @param {HTMLAnchorElement} settingsLink
 */
function initSettingsPanel(settingsLink) {
  initEmbeddedPanel({
    link: settingsLink, dialogId: 'settings-dialog', bodyId: 'settings-dialog-body',
    closeId: 'settings-dialog-close', title: 'Settings', closeMessage: SETTINGS_CLOSE_MESSAGE,
    // The embedded Settings form may be dirty (FR-040/041): it answers whether the panel may close.
    guard: (frame) => frame?.contentWindow?.owsfzSettings,
    // The page reads its configuration at load only and no event reports a change, so re-read it.
    afterClose: () => {
      refreshConfigDerivedState();
      // FR-145: however Settings was closed, no unsaved preview stays on this page.
      clearPreviewProperties(window);
      applyActivePalette(window, getApiKey());
    },
  });
}

/**
 * The modal-iframe panel shared by Settings and the Radio window (one code path, not a fork): a
 * fresh iframe on every open, four close paths into ONE close function, focus to the active tab,
 * the iframe removed on close.
 *
 * @param {{link: HTMLAnchorElement, dialogId: string, bodyId: string, closeId: string, title: string,
 *          closeMessage: string,
 *          guard?: (frame: HTMLIFrameElement|null) => ({requestClose: () => boolean}|undefined),
 *          afterClose?: () => void}} opts
 */
function initEmbeddedPanel(opts) {
  const settingsLink = opts.link;
  const dialogEl = /** @type {HTMLDialogElement|null} */ (document.getElementById(opts.dialogId));
  const bodyEl   = document.getElementById(opts.bodyId);
  const closeBtn = document.getElementById(opts.closeId);
  if (!dialogEl || !bodyEl || !closeBtn) return;

  /** @type {HTMLIFrameElement|null} */
  let frameEl = null;

  function openSettingsPanel() {
    if (dialogEl.open) return;
    // A fresh iframe on every open: Settings always shows the daemon's current configuration and no
    // second set of Settings timers runs while the panel is closed.
    // A disabled link has no href: its target is kept in data-href.
    const url = new URL(settingsLink.getAttribute('href') ?? settingsLink.dataset.href ?? '', location.href);
    if (!settingsLink.hasAttribute('href') && opts.dialogId === 'radio-dialog') return;   // disabled
    url.searchParams.set('embedded', '1');
    const iframe = document.createElement('iframe');
    iframe.title = opts.title;
    iframe.addEventListener('load', () => {
      // Focus moves into the panel: the active tab button.
      const tab = iframe.contentDocument?.querySelector('[role="tab"][aria-selected="true"]');
      if (tab instanceof iframe.contentWindow.HTMLElement) tab.focus();
    });
    iframe.src = url.pathname + url.search;
    bodyEl.replaceChildren(iframe);
    frameEl = iframe;
    dialogEl.showModal();
  }

  /**
   * The one close function. When the Settings form is dirty (FR-040) the embedded page asks the
   * FR-041 question; answering Cancel leaves the panel open with the edits intact.
   * @returns {boolean} true if the panel closed
   */
  function requestCloseSettings() {
    if (!dialogEl.open) return false;
    // The page is absent while the iframe is still loading: nothing can be dirty before the form exists.
    const guard = opts.guard?.(frameEl);
    if (guard && !guard.requestClose()) return false;
    dialogEl.close();
    return true;
  }

  // Every way the dialog can end (requestCloseSettings, or a native close) lands here once.
  dialogEl.addEventListener('close', () => {
    frameEl?.remove();
    frameEl = null;
    settingsLink.focus();
    opts.afterClose?.();
  });

  settingsLink.addEventListener('click', (ev) => {
    if (ev.button !== 0 || ev.ctrlKey || ev.metaKey || ev.shiftKey || ev.altKey) return;
    ev.preventDefault();
    openSettingsPanel();
  });

  closeBtn.addEventListener('click', () => { requestCloseSettings(); });

  // Escape on the main page. Handled on keydown so the browser's own close request never starts:
  // Chromium makes the dialog's `cancel` event NON-cancelable when Escape repeats without user
  // activation, and a preventDefault() there is then ignored (the guard was bypassed on the 3rd press).
  dialogEl.addEventListener('keydown', (ev) => {
    if (ev.key !== 'Escape') return;
    ev.preventDefault();
    requestCloseSettings();
  });
  // Backstop: any close request that still reaches `cancel` goes through the same guard.
  dialogEl.addEventListener('cancel', (ev) => {
    ev.preventDefault();
    requestCloseSettings();
  });

  // The embedded Settings page asks to close (its Close link, or Escape inside the iframe).
  window.addEventListener('message', (ev) => {
    if (ev.origin !== location.origin) return;
    if (!frameEl || ev.source !== frameEl.contentWindow) return;
    if (ev.data?.type === opts.closeMessage) requestCloseSettings();
  });
}
